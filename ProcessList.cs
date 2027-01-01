using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;

namespace WMMT;

internal static class ProcessList
{
    // PROCESSENTRY32W on x64. Only the two numeric IDs are needed.
    [StructLayout(LayoutKind.Explicit,Size=568)]
    struct Entry
    {
        [FieldOffset(0)] public int Size;
        [FieldOffset(8)] public int Pid;
        [FieldOffset(32)] public int Parent;
    }
    [DllImport("kernel32")] static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32")] static extern bool Process32FirstW(SafeFileHandle snapshot,ref Entry entry);
    [DllImport("kernel32")] static extern bool Process32NextW(SafeFileHandle snapshot,ref Entry entry);
    public static Dictionary<int,int> Parents()
    {
        var map=new Dictionary<int,int>();
        using var snap=CreateToolhelp32Snapshot(2,0);
        var entry=new Entry{Size=Marshal.SizeOf<Entry>()};
        if(!snap.IsInvalid && Process32FirstW(snap,ref entry))
            do {if(entry.Parent>0 && entry.Parent!=entry.Pid)map[entry.Pid]=entry.Parent;}
            while(Process32NextW(snap,ref entry));
        return map;
    }
    public static void Link(List<Row> rows,Dictionary<int,int> parents)
    {
        var byId=rows.ToDictionary(x=>x.Id);
        var children=new Dictionary<int,int>();
        for(int i=0;i<rows.Count;i++)
        {
            var child=rows[i];
            if(!parents.TryGetValue(child.Id,out int id))continue;
            // A new process can inherit a dead parent's PID. Never link to a newer process.
            if(!byId.TryGetValue(id,out var parent) || (child.Start!=0 && parent.Start>child.Start))
            {
                rows[i]=child with{ParentId=id};
                continue;
            }
            rows[i]=child with{ParentId=id,ParentName=parent.Name};
            children[id]=children.GetValueOrDefault(id)+1;
        }
        for(int i=0;i<rows.Count;i++)
            if(children.TryGetValue(rows[i].Id,out int count))rows[i]=rows[i] with{ChildCount=count};
    }

    public static List<Row> Filter(List<Row> rows,string query)
    {
        var text=query.Trim();
        if(text.Length==0)return rows;
        var colon=text.IndexOf(':');
        string kind=colon>0?text[..colon].ToLowerInvariant():"";
        if(kind is "parent" or "child" or "pid" or "exe")text=text[(colon+1)..].Trim();
        else kind="";
        if(text.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))text=text[..^4];
        if(text.Length==0)return rows;
        bool number=int.TryParse(text,out int pid);
        bool Matches(Row r)=>number && kind!="exe"?r.Id==pid:
            kind!="pid" && r.Name.Contains(text,StringComparison.OrdinalIgnoreCase);
        var hits=rows.Where(Matches).Select(x=>x.Id).ToHashSet();
        if(kind is "pid" or "exe")return rows.Where(x=>hits.Contains(x.Id)).ToList();
        var ancestors=rows.Where(x=>hits.Contains(x.Id) && x.ParentName!=null)
            .Select(x=>x.ParentId!.Value).ToHashSet();
        bool HasParent(Row r)=>r.ParentId is int p && (r.ParentName!=null && hits.Contains(p) ||
            kind=="parent" && number && p==pid && hits.Count==0);
        return rows.Where(r=>kind switch{
            "parent"=>HasParent(r),
            "child"=>ancestors.Contains(r.Id),
            _=>hits.Contains(r.Id)||HasParent(r)||ancestors.Contains(r.Id)
        }).ToList();
    }

    static Row Total(List<Row> list,bool expanded)
    {
        double? Sum(Func<Row,double?> read)=>list.Any(x=>read(x)!=null)?list.Sum(read):null;
        return list[0] with {
            Id=0,Start=0,Session=-1,ParentName=null,ParentId=null,ChildCount=0,GroupSize=list.Count,Expanded=expanded,
            Resident=list.Sum(x=>x.Resident),Private=list.Sum(x=>x.Private),Handles=list.Sum(x=>x.Handles),
            Threads=list.Sum(x=>x.Threads),Cores=Sum(x=>x.Cores),Read=Sum(x=>x.Read),Write=Sum(x=>x.Write),
            Other=Sum(x=>x.Other),Gpu=list.Max(x=>x.Gpu),Local=Sum(x=>x.Local),Shared=Sum(x=>x.Shared),
            Class=0,State="Group",Quiet=0,Growth=list.Sum(x=>x.Growth),HandleGrowth=list.Sum(x=>x.HandleGrowth),
            Dedicated=Sum(x=>x.Dedicated),GpuCommit=Sum(x=>x.GpuCommit),Flag=list.Any(x=>x.Flag),
            DownMbps=Sum(x=>x.DownMbps),UpMbps=Sum(x=>x.UpMbps)
        };
    }
    static readonly Dictionary<string,System.Reflection.PropertyInfo> columns=typeof(Row).GetProperties().ToDictionary(x=>x.Name);
    internal static void Check(Row seed)
    {
        var a=seed with{Name="editor",Id=42,Start=10,ParentId=null,ParentName=null,ChildCount=0,Resident=100,Private=50,Gpu=null};
        var b=a with{Name="worker",Id=43,Start=20};
        var c=b with{Id=44,Start=21};
        var d=a with{Name="old",Id=45,Start=5};
        var list=new List<Row>{a,b,c,d};
        Link(list,new(){{43,42},{44,42},{45,42}});
        bool Has(string q,params int[] ids)=>Filter(list,q).Select(r=>r.Id).SequenceEqual(ids);
        if(!Has("EDITOR.exe",42,43,44) || !Has("parent:42",43,44) ||
           !Has("parent:editor",43,44) || !Has("child:worker.exe",42) || !Has("43",42,43) ||
           !Has("pid:43",43) || !Has("exe:worker",43,44) || !Has("child:45") || list[0].ChildCount!=2)
            throw new Exception("Family filtering failed.");
        var groups=Display(list,"PrivateMiB",ListSortDirection.Descending,true,_=>false);
        var open=Display(list,"PrivateMiB",ListSortDirection.Descending,true,_=>true);
        if(groups.Count!=3 || groups[0].GroupSize!=2 || groups[0].Resident!=200 || groups[0].Gpu!=null ||
            Controls.Allowed(groups[0]) || open.Count!=5 || !open[1].Nested || open[1].Id!=43)
            throw new Exception("Executable grouping failed.");
    }
    public static List<Row> Display(List<Row> rows,string sort,ListSortDirection direction,bool grouped,Func<string,bool> isOpen)
    {
        var property=columns[sort=="Label"?"Name":sort];
        object? Key(Row row)=>property.GetValue(row);
        IOrderedEnumerable<Row> Order(IEnumerable<Row> data)=>
            (direction==ListSortDirection.Descending?data.OrderByDescending(Key):data.OrderBy(Key))
            .ThenBy(r=>r.Name,StringComparer.OrdinalIgnoreCase).ThenBy(r=>r.Id);
        if(!grouped)return Order(rows).ToList();
        var heads=new List<Row>();
        var children=new Dictionary<string,List<Row>>(StringComparer.OrdinalIgnoreCase);
        foreach(var group in rows.GroupBy(r=>r.Name,StringComparer.OrdinalIgnoreCase))
        {
            if(group.Count()==1){heads.Add(group.First());continue;}
            var members=group.ToList();
            var head=Total(members,isOpen(group.Key));
            heads.Add(head);
            if(head.Expanded)children[head.Name]=members;
        }
        var result=new List<Row>();
        foreach(var head in Order(heads))
        {
            result.Add(head);
            if(head.Expanded)
                foreach(var item in Order(children[head.Name]))result.Add(item with{Nested=true});
        }
        return result;
    }
}
