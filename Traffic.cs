using System.Runtime.InteropServices;

namespace WMMT;

// Windows x64 ETW ABI. Read only PID and byte count from the network events.
internal sealed class Traffic : IDisposable
{
    [StructLayout(LayoutKind.Explicit,Size=448)]
    struct Log
    {
        [FieldOffset(8)] public nint LoggerName;
        [FieldOffset(28)] public uint ProcessTraceMode;
        [FieldOffset(424)] public nint Callback;
    }
    [StructLayout(LayoutKind.Explicit,Size=120)]
    struct Properties
    {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(40)] public uint Clock;
        [FieldOffset(44)] public uint Flags;
        [FieldOffset(48)] public uint BufferKB;
        [FieldOffset(52)] public uint MinBuffers;
        [FieldOffset(56)] public uint MaxBuffers;
        [FieldOffset(64)] public uint Mode;
        [FieldOffset(68)] public uint Flush;
        [FieldOffset(80)] public uint EventsLost;
        [FieldOffset(92)] public uint RealTimeBuffersLost;
        [FieldOffset(116)] public uint NameOffset;
    }
    delegate void Callback(nint record);
    const string Lib="advapi32";
    [DllImport(Lib,CharSet=CharSet.Unicode)]static extern uint StartTraceW(out ulong handle,string name,nint properties);
    [DllImport(Lib)]static extern uint EnableTraceEx2(ulong session,in Guid provider,uint control,byte level,ulong any,ulong all,uint timeout,nint parameters);
    [DllImport(Lib,SetLastError=true)]static extern ulong OpenTraceW(ref Log log);
    [DllImport(Lib)]static extern uint ProcessTrace(ref ulong handle,uint count,nint start,nint end);
    [DllImport(Lib)]static extern uint CloseTrace(ulong handle);
    [DllImport(Lib)]static extern uint ControlTraceW(ulong session,nint name,nint properties,uint command);

    static readonly Guid provider=new("7dd42a49-5329-4832-8dfd-43d979153a88");
    readonly Callback callback;
    readonly nint props=Marshal.AllocHGlobal(1024);
    readonly nint name;
    ulong session,handle=ulong.MaxValue;
    bool started,closed;
    volatile string? error;
    Thread? reader;
    internal struct Bytes { public long Down,Up; }
    readonly object gate=new();
    Dictionary<int,Bytes> totals=new();
    public string State=>error??"TCP + UDP";
    public bool Enabled=>error==null;

    internal static void Check()
    {
        using var sample=new Traffic(false);
        nint memory=Marshal.AllocHGlobal(128);
        try
        {
            Marshal.Copy(new byte[128],0,memory,128);
            Marshal.StructureToPtr(provider,memory+24,false);
            Marshal.WriteInt16(memory,86,8);Marshal.WriteIntPtr(memory,96,memory+112);
            Marshal.WriteInt32(memory,112,101);Marshal.WriteInt32(memory,116,512);
            foreach(short id in new short[]{10,11,26,27,42,43,58,59,12,14})
            {
                Marshal.WriteInt16(memory,40,id);
                sample.OnEvent(memory);
            }
            var counts=sample.Take()[101];
            if(counts.Down!=2048 || counts.Up!=2048 || sample.Take().Count!=0)
                throw new InvalidOperationException("TCP and UDP byte accounting mismatch.");
        }
        finally{Marshal.FreeHGlobal(memory);}
    }
    public Traffic(bool live=true)
    {
        callback=OnEvent;
        string title="WMMT.Network."+Environment.ProcessId;
        name=Marshal.StringToHGlobalUni(title);
        if(!live)return;
        try
        {
            Marshal.Copy(new byte[1024],0,props,1024);
            var settings=new Properties{Size=1024,Clock=1,Flags=0x20000,BufferKB=64,MinBuffers=4,MaxBuffers=32,
                Mode=0x10000100,Flush=1,NameOffset=120};
            Marshal.StructureToPtr(settings,props,false);
            uint code=StartTraceW(out session,title,props);
            if(code!=0){error=$"ETW start failed ({code})";return;}
            started=true;
            var log=new Log{LoggerName=name,ProcessTraceMode=0x10000100,Callback=Marshal.GetFunctionPointerForDelegate(callback)};
            handle=OpenTraceW(ref log);
            if(handle==ulong.MaxValue){error=$"ETW open failed ({Marshal.GetLastWin32Error()})";return;}
            code=EnableTraceEx2(session,in provider,1,5,0x30,0,1500,0);
            if(code!=0){error=$"ETW provider unavailable ({code})";return;}
            reader=new Thread(()=>{
                var h=handle;
                var result=ProcessTrace(ref h,1,0,0);
                error=$"ETW stopped ({result})";
            }){IsBackground=true,Name="WMMT byte counters"};
            reader.Start();
        }
        catch(Exception e){error=e.Message;}
    }
    void OnEvent(nint record)
    {
        int kind=Marshal.ReadInt16(record,40);
        if(kind is not (10 or 11 or 26 or 27 or 42 or 43 or 58 or 59) ||
           Marshal.ReadInt16(record,86)<8 || Marshal.PtrToStructure<Guid>(record+24)!=provider)return;
        var data=Marshal.ReadIntPtr(record,96);
        if(data==0)return;
        int pid=Marshal.ReadInt32(data);
        uint bytes=(uint)Marshal.ReadInt32(data,4);
        if(pid<=0 || bytes==0)return;
        lock(gate)
        {
            ref var current=ref CollectionsMarshal.GetValueRefOrAddDefault(totals,pid,out _);
            if((kind&1)==0)current.Up+=bytes;else current.Down+=bytes;
        }
    }
    public Dictionary<int,Bytes> Take()
    {
        lock(gate){var result=totals;totals=new();return result;}
    }
    public void Dispose()
    {
        if(closed)return;
        closed=true;
        if(started)ControlTraceW(session,0,props,1);
        if(handle!=ulong.MaxValue)CloseTrace(handle);
        if(reader?.IsAlive==true)reader.Join(2000);
        Marshal.FreeHGlobal(name);Marshal.FreeHGlobal(props);
        GC.KeepAlive(callback);
    }
}
