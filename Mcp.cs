using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WMMT;

internal static class Mcp
{
    static readonly object info=new {name="wmmt",version="0.3.1"};
    static readonly object capabilities=new {tools=new {}};
    static readonly object[] tools=[
        Tool("wmmt_ai","Local STRATA, LM Studio and Forge Neo models and available generation telemetry. Reads local services without running inference.",new {}),
        Tool("wmmt_status","Live system, pagefile, foreground WM_NULL delay and GPU metrics. Memory is bytes, rates per second, GPU clocks MHz, power W, temperature C.",new {}),
        Tool("wmmt_processes","Live process samples with parent ID, parent name and child count. CPU is % of machine. Filter by name or PID including direct relatives. Use exe: or pid: for matches only, parent: to find children, child: to find parents.",
            new {filter=new {type="string"},sort=new {type="string",@enum=new[]{"cpu","ram","private","handles","vram","gpu","io","other","up","down"}},limit=new{type="integer",minimum=1,maximum=100}}),
        Tool("wmmt_network","Ethernet, Wi-Fi and virtual interface link speeds and throughput in Mbps, top TCP/UDP processes when enabled, local SNMP notifications.",new {}),
        Tool("wmmt_history","Local peak history by exact executable name without .exe, or omit app for system. Up to 120 time buckets. Min free VRAM, max other values. Unix seconds.",
            new {app=new{type="string"},minutes=new{type="integer",minimum=1,maximum=43200}}),
        Tool("wmmt_apps","Names in the last 30 days of recorded history, including exited apps. Optional substring filter.",new{filter=new{type="string"}})
    ];
    static object Tool(string name,string description,object properties)=>new{name,description,
        inputSchema=new{type="object",properties,additionalProperties=false},annotations=new{readOnlyHint=true,destructiveHint=false,openWorldHint=false}};

    static object Call(string name,JsonNode? args)
    {
        if(name=="wmmt_ai") return new{engines=new Ai().Read().GetAwaiter().GetResult()};
        string filter=args?["filter"]?.GetValue<string>()??"";
        if(name is "wmmt_apps" or "wmmt_history")
        {
            using var db=new History(History.FileName,true);
            if(name=="wmmt_apps") return new{apps=db.Apps().Where(x=>x.Contains(filter,StringComparison.OrdinalIgnoreCase)).ToArray()};
            string app=args?["app"]?.GetValue<string>()??"";
            int minutes=args?["minutes"]?.GetValue<int>()??1440;
            if(minutes is <1 or >43200) throw new ArgumentException("Minutes must be 1–43200.");
            var series=db.Series(app,minutes,120);
            return new{app,minutes,columns=Point.Labels,data=series.Select(p=>new{time=p.Stamp,values=p.Values()}).ToArray()};
        }
        if(name is not ("wmmt_status" or "wmmt_processes" or "wmmt_network")) throw new ArgumentException("Unknown tool.");
        using var sampler=new Sampler();
        sampler.Sample();
        Thread.Sleep(1050);
        var f=sampler.Sample();
        if(name=="wmmt_status") return f with {Rows=[]};
        if(name=="wmmt_network") return new {f.Time,f.Network,traps=Traps.Read(),apps=f.Rows
            .Where(x=>x.DownMbps+x.UpMbps>0).OrderByDescending(x=>x.DownMbps+x.UpMbps).Take(20)
            .Select(x=>new{x.Name,x.Id,x.DownMbps,x.UpMbps}).ToArray()};
        string sort=args?["sort"]?.GetValue<string>()??"cpu";
        int limit=args?["limit"]?.GetValue<int>()??15;
        if(limit is <1 or >100) throw new ArgumentException("Limit must be 1–100.");
        double? Key(Row r)=>sort switch {
            "cpu"=>r.Cores,"ram"=>r.Resident,"private"=>r.Private,"handles"=>r.Handles,
            "vram"=>r.Dedicated,"gpu"=>r.Gpu,"io"=>r.Read+r.Write,"other"=>r.Other,"up"=>r.UpMbps,"down"=>r.DownMbps,
            _=>throw new ArgumentException("Unknown sort field.") };
        return new {f.Time,processes=ProcessList.Filter(f.Rows,filter)
            .OrderByDescending(Key).Take(limit).Select(r=>new{r.Name,r.Id,r.ParentId,r.ParentName,r.ChildCount,r.Since,r.State,r.Priority,r.Cpu,r.Cores,r.RamMiB,
            r.PrivateMiB,r.Handles,r.Threads,r.ReadMiB,r.WriteMiB,r.Other,r.DownMbps,r.UpMbps,r.Gpu,r.DedicatedMiB,r.VramMiB,r.SharedMiB,r.GpuCommitMiB,r.Flag}).ToArray()};
    }

    public static void Run()
    {
        using var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
        using var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
        while(input.ReadLine() is {} line)
        {
            JsonNode? id=null;
            void Error(int code,string message)=>output.WriteLine(JsonSerializer.Serialize(new{jsonrpc="2.0",id,error=new{code,message}}));
            try
            {
                var request=JsonNode.Parse(line)?.AsObject()??throw new JsonException();
                id=request["id"];
                string? method=request["method"]?.GetValue<string>();
                if(method==null || request["jsonrpc"]?.GetValue<string>()!="2.0"){Error(-32600,"Invalid request");continue;}
                if(id==null) continue;
                var args=request["params"];
                object result;
                switch(method)
                {
                    case "initialize":
                        var v=args?["protocolVersion"]?.GetValue<string>();
                        result=new{protocolVersion=v is "2024-11-05" or "2025-03-26" or "2025-06-18"?v:"2025-11-25",capabilities,serverInfo=info};break;
                    case "ping":result=new{};break;
                    case "tools/list":result=new{tools};break;
                    case "tools/call":
                        try
                        {
                            object data=Call(args?["name"]?.GetValue<string>()??"",args?["arguments"]);
                            result=new{content=new[]{new{type="text",text=JsonSerializer.Serialize(data)}},structuredContent=data};
                        }
                        catch(Exception e){result=new{isError=true,content=new[]{new{type="text",text=e.Message}}};}
                        break;
                    default:Error(-32601,"Method not found");continue;
                }
                output.WriteLine(JsonSerializer.Serialize(new{jsonrpc="2.0",id,result}));
            }
            catch(JsonException){Error(-32700,"Invalid JSON");}
            catch(Exception){Error(-32602,"Invalid parameters");}
        }
    }
}
