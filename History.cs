using System.IO;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Text;

namespace WMMT;

// One row per executable name per minute. The empty name denotes system totals.
internal record Point(long Stamp,string App,double? Cpu,double? Ram,double? Private,double? Handles,
    double? Threads,double? Read,double? Write,double? Other,double? Gpu,double? Dedicated,
    double? Shared,double? Local,double? GpuCommit,double? ThreeD,double? Compute,double? Copy,
    double? Encode,double? Decode,double? Watts,double? Temp,double? File,double? PageIn,double? PageOut,
    double? Delay,double? Free,double? Clock,double? MemoryClock,double? MemoryBusy,double? Pool,
    double? Down,double? Up,double? WiredDown,double? WiredUp,double? WiredRx,double? WiredTx,
    double? WifiDown,double? WifiUp,double? WifiRx,double? WifiTx)
{
    public static readonly string[] Labels=["CPU %","Resident MiB","Commit MiB","Handles","Threads","I/O read MiB/s",
        "I/O write MiB/s","Other ops/s","GPU %","Dedicated MiB","Shared MiB","Local MiB","GPU commit MiB",
        "3D %","Compute %","Copy %","Encode %","Decode %","Power W","Temperature °C","Pagefile MiB",
        "Pages in/s","Pages out/s","UI probe ms","VRAM free MiB","Graphics MHz","Memory MHz","Memory busy %","Nonpaged MiB",
        "Download Mbps","Upload Mbps","Ethernet down Mbps","Ethernet up Mbps","Ethernet RX link Mbps","Ethernet TX link Mbps",
        "Wi-Fi down Mbps","Wi-Fi up Mbps","Wi-Fi RX link Mbps","Wi-Fi TX link Mbps"];
    public double?[] Values()=>[Cpu,Ram,Private,Handles,Threads,Read,Write,Other,Gpu,Dedicated,Shared,Local,GpuCommit,
        ThreeD,Compute,Copy,Encode,Decode,Watts,Temp,File,PageIn,PageOut,Delay,Free,Clock,MemoryClock,MemoryBusy,Pool,
        Down,Up,WiredDown,WiredUp,WiredRx,WiredTx,WifiDown,WifiUp,WifiRx,WifiTx];
    public static Point From(long time,string app,double?[] v)=>new(time,app,v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7],v[8],
        v[9],v[10],v[11],v[12],v[13],v[14],v[15],v[16],v[17],v[18],v[19],v[20],v[21],v[22],v[23],v[24],v[25],v[26],v[27],v[28],
        v[29],v[30],v[31],v[32],v[33],v[34],v[35],v[36],v[37],v[38]);
    public static IEnumerable<Point> Snapshot(Frame f)
    {
        long t=f.Time.ToUnixTimeSeconds();
        const double M=1048576;
        var g=f.Gpu;
        var lan=f.Network.Ethernet;var wifi=f.Network.Wlan;
        yield return new(t,"",f.Cpu,(f.Total-f.Available)/M,f.Commit/M,f.Handles,f.Threads,null,null,null,g.Busy,
            g.Used/M,g.Shared/M,null,null,g.ThreeD,g.Compute,g.Copy,g.Encode,g.Decode,g.Power,g.Temp,
            f.FileUsed/M,f.PagesIn,f.PagesOut,f.ProbeMs,g.Free/M,g.Clock,g.MemoryClock,g.MemoryBusy,f.Nonpaged/M,
            f.Network.Down,f.Network.Upload,lan?.Down,lan?.Upload,lan?.RxSpeed,lan?.TxSpeed,wifi?.Down,wifi?.Upload,wifi?.RxSpeed,wifi?.TxSpeed);
        foreach(var a in f.Rows.GroupBy(r=>r.Name,StringComparer.OrdinalIgnoreCase))
        {
            double? Sum(Func<Row,double?> read)=>a.Any(r=>read(r)!=null)?a.Sum(read):null;
            yield return new(t,a.Key,Sum(r=>r.Cpu),a.Sum(r=>r.RamMiB),a.Sum(r=>r.PrivateMiB),a.Sum(r=>r.Handles),
                a.Sum(r=>r.Threads),Sum(r=>r.ReadMiB),Sum(r=>r.WriteMiB),Sum(r=>r.Other),a.Max(r=>r.Gpu),
                Sum(r=>r.DedicatedMiB),Sum(r=>r.SharedMiB),Sum(r=>r.VramMiB),Sum(r=>r.GpuCommitMiB),
                null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,null,
                Sum(r=>r.DownMbps),Sum(r=>r.UpMbps),null,null,null,null,null,null,null,null);
        }
    }
}
internal partial class History : IDisposable
{
    const string Lib="winsqlite3";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Reader(nint p,int count,nint values,nint names);
    [DllImport(Lib)] static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)]string file,out nint db,int flags,nint vfs);
    [DllImport(Lib)] static extern int sqlite3_exec(nint db,[MarshalAs(UnmanagedType.LPUTF8Str)]string sql,Reader? callback,nint data,nint err);
    [DllImport(Lib)] static extern nint sqlite3_errmsg(nint db);
    [DllImport(Lib)] static extern int sqlite3_close(nint db);
    public static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WMMT");
    public static readonly string FileName=Path.Combine(Folder,"metrics.db");
    static readonly CultureInfo CI=CultureInfo.InvariantCulture;
    static readonly string[] Columns=Point.Labels.Select((_,i)=>"v"+i).ToArray();
    readonly nint db;
    bool closed;
    readonly Dictionary<string,double?[]> pending=new(StringComparer.OrdinalIgnoreCase);
    long last,pruned;
    public History(string path,bool readOnly=false)
    {
        if(!readOnly) Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if(sqlite3_open_v2(path,out db,readOnly?1:6,0)!=0) {sqlite3_close(db);throw new IOException("History unavailable. Start WMMT to record samples.");}
        Exec("PRAGMA busy_timeout=3000;");
        if(!readOnly)
            Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; CREATE TABLE IF NOT EXISTS samples("+
                "app TEXT COLLATE NOCASE, stamp INTEGER,"+string.Join(",",Columns.Select(c=>c+" REAL"))+
                ", PRIMARY KEY(app,stamp)) WITHOUT ROWID; CREATE INDEX IF NOT EXISTS bytime ON samples(stamp)");
        if(!readOnly)
        {
            Exec("BEGIN IMMEDIATE");
            try
            {
                var existing=new HashSet<string>();
                Exec("PRAGMA table_info(samples)",v=>existing.Add(v[1]!));
                foreach(string column in Columns)
                    if(!existing.Contains(column))Exec($"ALTER TABLE samples ADD COLUMN {column} REAL");
                Exec("COMMIT");
            }
            catch {Exec("ROLLBACK");Dispose();throw;}
        }
    }
    void Exec(string sql,Action<string?[]>? visit=null)
    {
        Exception? error=null;
        int Read(nint p,int count,nint values,nint names)
        {
            try
            {
                var fields=new string?[count];
                for(int i=0;i<count;i++) fields[i]=Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(values,i*IntPtr.Size));
                visit!(fields);return 0;
            }
            catch(Exception e){error=e;return 1;}
        }
        lock(this)
        {
            ObjectDisposedException.ThrowIf(closed,this);
            if(sqlite3_exec(db,sql,visit==null?null:Read,0,0)!=0)
                throw error??new IOException(Marshal.PtrToStringUTF8(sqlite3_errmsg(db)));
        }
    }
    static string Quote(string s)=>"'"+s.Replace("'","''").Replace("\0","")+"'";
    public void Record(Frame frame)
    {
        foreach(var point in Point.Snapshot(frame))
        {
            var values=point.Values();
            if(!pending.TryGetValue(point.App,out var peak)) pending[point.App]=values;
            else for(int i=0;i<values.Length;i++)
                if(values[i]!=null && (peak[i]==null || (i==24?values[i]<peak[i]:values[i]>peak[i]))) peak[i]=values[i];
        }
        var t=frame.Time.ToUnixTimeSeconds();
        if(t-last>=60 || t<last) Flush(t);
    }
    public void Flush(long t)
    {
        if(pending.Count==0) return;
        var sql=new StringBuilder("BEGIN IMMEDIATE; INSERT OR REPLACE INTO samples VALUES ");
        foreach(var (app,values) in pending)
        {
            sql.Append('(').Append(Quote(app)).Append(',').Append(t);
            for(int i=0;i<values.Length;i++) sql.Append(',').Append(values[i]?.ToString(i>=29?"0.######":"0.###",CI)??"NULL");
            sql.Append("),");
        }
        sql.Length--;
        sql.Append(';');
        if(t-pruned>=3600) sql.Append("DELETE FROM samples WHERE stamp<").Append(t-30*86400).Append(';');
        try {Exec(sql.Append("COMMIT;").ToString());}
        catch {try {Exec("ROLLBACK;");}catch{} throw;}
        pending.Clear();last=t;if(t-pruned>=3600) pruned=t;
    }
    public List<string> Apps()
    {
        var result=new List<string>();
        Exec("WITH RECURSIVE names(app) AS (SELECT min(app) FROM samples WHERE app<>'' "+
             "UNION ALL SELECT (SELECT min(s.app) FROM samples s WHERE s.app>n.app) FROM names n WHERE n.app IS NOT NULL) "+
             "SELECT app FROM names WHERE app IS NOT NULL",v=>result.Add(v[0]!));
        return result;
    }
    public List<Point> Series(string app,int minutes,int maxPoints=600)
    {
        var list=new List<Point>();
        long from=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-60L*minutes;
        int width=Math.Max(1,(int)Math.Ceiling(60d*minutes/maxPoints));
        var fields=string.Join(",",Columns.Select((c,i)=>(i==24?"min(":"max(")+c+")"));
        Exec($"SELECT max(stamp),{fields} FROM samples WHERE app={Quote(app)} AND stamp>={from} GROUP BY stamp/{width} ORDER BY max(stamp)",
            v=>list.Add(Point.From(long.Parse(v[0]!,CI),app,v.Skip(1).Select(s=>s==null?(double?)null:double.Parse(s,CI)).ToArray())));
        return list;
    }
    public void Dispose(){lock(this){if(!closed)sqlite3_close(db);closed=true;}}
}
