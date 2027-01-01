using System.Formats.Asn1;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace WMMT;
internal record Notification(DateTimeOffset Time,string Version,string Oid,string Event);
internal record TrapLog(string Status,List<Notification> Recent);

internal sealed class Traps : IDisposable
{
    const string Running=@"Local\WMMT.Traps";
    const string TestName=@"Local\WMMT.Traps.Test";
    const string TrapOid="1.3.6.1.6.3.1.1.4.1.0";
    const string Standard="1.3.6.1.6.3.1.1.5.";
    const string TestOid="1.3.6.1.2.1.88.2.0.1";
    static string PathName=>Path.Combine(History.Folder,"traps.json");
    static readonly IPEndPoint Local=new(IPAddress.Loopback,162);
    readonly Mutex mutex=new(true,Running,out _);
    readonly EventWaitHandle test=new(false,EventResetMode.AutoReset,TestName);
    readonly CancellationTokenSource cancel=new();
    readonly UdpClient socket=new(AddressFamily.InterNetwork);
    readonly List<Notification> recent;
    readonly Task? listen;
    readonly RegisteredWaitHandle? tester;
    public Traps()
    {
        recent=Read().Recent;
        try
        {
            socket.ExclusiveAddressUse=true;
            socket.Client.Bind(Local);
            Save("127.0.0.1  ·  UDP 162");
            tester=ThreadPool.RegisterWaitForSingleObject(test,(_,_)=>{
                try{using var client=new UdpClient(AddressFamily.InterNetwork);client.Send(TestPacket(),Local);}
                catch(SocketException){}
            },null,Timeout.Infinite,false);
            listen=Listen();
        }
        catch(SocketException e){Save($"Listener unavailable  ·  {e.SocketErrorCode}");}
    }
    public static bool Test()
    {
        if(!EventWaitHandle.TryOpenExisting(TestName,out var e))return false;
        using(e)return e.Set();
    }
    public static TrapLog Read()
    {
        bool alive=Mutex.TryOpenExisting(Running,out var m);m?.Dispose();
        try
        {
            var log=JsonSerializer.Deserialize<TrapLog>(File.ReadAllBytes(PathName));
            if(log?.Recent!=null)return alive?log:log with {Status="Start recorder to receive traps"};
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){}
        return new("Listener offline",[]);
    }
    void Save(string status)
    {
        try
        {
            Directory.CreateDirectory(History.Folder);
            var temp=PathName+".tmp";
            File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(new TrapLog(status,recent)));
            File.Move(temp,PathName,true);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }
    async Task Listen()
    {
        try
        {
            while(!cancel.IsCancellationRequested)
            {
                var msg=await socket.ReceiveAsync(cancel.Token);
                var note=msg.RemoteEndPoint.Address.Equals(IPAddress.Loopback)?Decode(msg.Buffer):null;
                if(note!=null)
                {
                    recent.Insert(0,note);
                    if(recent.Count>32)recent.RemoveRange(32,recent.Count-32);
                    Save("127.0.0.1  ·  UDP 162");
                }
                await Task.Delay(100,cancel.Token);
            }
        }
        catch(OperationCanceledException){}
        catch(ObjectDisposedException){}
        catch(SocketException e){Save($"Listener stopped  ·  {e.SocketErrorCode}");}
    }
    static Asn1Tag Context(int tag)=>new(TagClass.ContextSpecific,tag,true);
    static Asn1Tag App(int tag)=>new(TagClass.Application,tag);
    static string Oid(AsnReader r)
    {
        if(r.PeekEncodedValue().Length>128)throw new AsnContentException();
        return r.ReadObjectIdentifier();
    }
    internal static Notification? Decode(byte[] buffer)
    {
        if(buffer.Length>8192)return null;
        try
        {
            var root=new AsnReader(buffer,AsnEncodingRules.BER);
            var seq=root.ReadSequence();root.ThrowIfNotEmpty();
            if(!seq.TryReadInt32(out int v) || v is not (0 or 1))return null;
            if(!seq.TryReadPrimitiveOctetString(out var community) || community.Length>255)return null;
            var pdu=seq.ReadSequence(Context(v==0?4:7));seq.ThrowIfNotEmpty();
            string? id=null;
            if(v==0)
            {
                string enterprise=Oid(pdu);
                if(!pdu.TryReadPrimitiveOctetString(out var addr,App(0)) || addr.Length!=4 ||
                    !pdu.TryReadInt32(out int generic) || generic is <0 or >6 ||
                    !pdu.TryReadInt32(out int specific) || specific<0 || !pdu.TryReadUInt32(out _,App(3)))return null;
                id=generic==6?enterprise+".0."+specific:Standard+(generic+1);
            }
            else
            {
                if(!pdu.TryReadInt32(out _) || !pdu.TryReadInt32(out int status) || status!=0 ||
                   !pdu.TryReadInt32(out int index) || index!=0)return null;
            }
            var bindings=pdu.ReadSequence();pdu.ThrowIfNotEmpty();
            int count=0;
            while(bindings.HasData)
            {
                if(++count>128)return null;
                var pair=bindings.ReadSequence();
                var key=Oid(pair);
                if(v==1 && key==TrapOid)id=Oid(pair);
                else pair.ReadEncodedValue();
                pair.ThrowIfNotEmpty();
            }
            if(id==null)return null;
            string label=id switch {
                Standard+"1"=>"Cold start", Standard+"2"=>"Warm start", Standard+"3"=>"Link down",
                Standard+"4"=>"Link up", Standard+"5"=>"Authentication failure", Standard+"6"=>"EGP loss",
                TestOid=>"Test notification",_=>"Notification"};
            return new(DateTimeOffset.Now,v==0?"v1":"v2c",id,label);
        }
        catch(AsnContentException){return null;}
    }
    internal static byte[] TestPacket()
    {
        var w=new AsnWriter(AsnEncodingRules.BER);
        using(w.PushSequence())
        {
            w.WriteInteger(1);w.WriteOctetString("wmmt-test"u8);
            using(w.PushSequence(Context(7)))
            {
                w.WriteInteger(1);w.WriteInteger(0);w.WriteInteger(0);
                using(w.PushSequence())
                {
                    using(w.PushSequence()){w.WriteObjectIdentifier("1.3.6.1.2.1.1.3.0");w.WriteInteger(1,App(3));}
                    using(w.PushSequence()){w.WriteObjectIdentifier(TrapOid);w.WriteObjectIdentifier(TestOid);}
                }
            }
        }
        return w.Encode();
    }
    public void Dispose()
    {
        tester?.Unregister(null);cancel.Cancel();socket.Dispose();
        listen?.Wait(1500);test.Dispose();cancel.Dispose();mutex.Dispose();
    }
}
