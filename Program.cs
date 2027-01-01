using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Interop;

namespace WMMT;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(RestartChecks.IsProbe)return RestartChecks.Probe(args);
        if(args.SequenceEqual(["--check-restart"]))return RestartChecks.Run();
        if(args.SequenceEqual(["--traffic"]))return TrafficBridge.Run();
        if(args.SequenceEqual(["--test-child"])){Thread.Sleep(12000);return 0;}
        if(args.SequenceEqual(["--check-rules"]))return RuleChecks.Run();
        if(args.Contains("--record"))return Recorder.Run();
        if(args.Length>=2 && args[0]=="--export")
        {
            try
            {
                string path=Path.GetFullPath(args[1]);
                string ext=Path.GetExtension(path).ToLowerInvariant();
                if(ext is not (".csv" or ".json"))return 2;
                int hours=args.Length>2?int.Parse(args[2]):24;
                if(hours is <1 or >720)return 2;
                string? name=args.Length>3?args[3]:"";
                if(name=="*")name=null;
                using var db=new History(History.FileName,true);
                using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                db.Export(stream,ext==".json",name,hours,default);
                return 0;
            }
            catch{return 1;}
        }
        if(args.Contains("--enable-recorder")||args.Contains("--disable-recorder"))
        {
            try{Recorder.Configure(args.Contains("--enable-recorder"));return 0;}catch{return 1;}
        }
        if(args.Contains("--mcp")){Mcp.Run();return 0;}
        if(args.Contains("--check"))
        {
            try
            {
                using var sampler=new Sampler();
                using var hist=new History(":memory:");
                var first=sampler.Sample();hist.Record(first);
                using(var sink=new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,0)))
                using(var source=new System.Net.Sockets.UdpClient())
                {
                    source.Send(new byte[1024],1024,(System.Net.IPEndPoint)sink.Client.LocalEndPoint!);
                    var peer=new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,0);
                    sink.Receive(ref peer);
                }
                Thread.Sleep(2250);
                var f=sampler.Sample();
                hist.Record(f);hist.Flush(f.Time.ToUnixTimeSeconds());
                CheckAi();
                ProcessList.Check(f.Rows.First());
                Traffic.Check();
                var test=Traps.TestPacket();
                if(Traps.Decode(test)?.Version!="v2c" || Traps.Decode(test[..^1])!=null ||
                    Traps.Decode(new byte[9000])!=null || NetworkMeter.Rate(100,110,3)!=null ||
                    NetworkMeter.Rate(125000000,0,1)!=1000)throw new Exception("Network check failed.");
                using var csv=new MemoryStream();
                using var json=new MemoryStream();
                long n=hist.Export(csv,false,null,24,default);
                long j=hist.Export(json,true,null,24,default);
                if(n==0 || j!=n || JsonNode.Parse(json.ToArray())!["records"]!.AsArray().Count!=n ||
                    System.Text.Encoding.UTF8.GetString(csv.ToArray()).Count(c=>c=='\n')!=n+1)
                    throw new Exception("Export row count mismatch.");
                using var one=new MemoryStream();
                if(hist.Export(one,true,"",1,default)<1)
                    throw new Exception("System export filter mismatch.");
                var past=f with {Time=f.Time.AddDays(-31)};
                hist.Record(past);
                hist.Record(f with {Time=f.Time.AddSeconds(90)});
                if(hist.Series("",43200).Any(x=>x.Stamp<past.Time.AddDays(1).ToUnixTimeSeconds()))
                    throw new Exception("History range test failed.");
                if(f.Total<=0 || f.Rows.Count==0 || hist.Series("",60).Count<1 || hist.Apps().Count==0 ||
                    hist.Series("x' OR 1=1 --",60).Count!=0 || f.Rows.Any(r=>r.Id==Environment.ProcessId && Controls.Allowed(r)))
                    throw new Exception("Sampler, storage, or guard test failed.");
                File.WriteAllText("check.json",JsonSerializer.Serialize(new{system=f with{Rows=[]},
                    linked=f.Rows.Count(r=>r.ParentName!=null),
                    self=f.Rows.First(r=>r.Id==Environment.ProcessId).Parent,
                    traffic=f.Rows.Where(r=>r.DownMbps+r.UpMbps>0).OrderByDescending(r=>r.DownMbps+r.UpMbps)
                        .Select(r=>new{r.Name,r.DownMbps,r.UpMbps}).ToArray(),
                    top=f.Rows.OrderByDescending(x=>x.Dedicated).Take(3),count=f.Rows.Count,apps=hist.Apps().Count}));
                return 0;
            }
            catch(Exception ex){File.WriteAllText("check.json",ex.ToString());return 1;}
        }
        return Start(args);
    }
    static void CheckAi()
    {
        var native=Ai.Strata(JsonNode.Parse("""{"engine":{"model":"test"},"live":{"state":"generating","generated":12,"tok_s":42.5}}""")!);
        var loaded=Ai.Loaded(JsonNode.Parse("""{"models":[{"key":"offline","loaded_instances":[]},{"key":"loaded","loaded_instances":[{"id":"model-A"}]}]}""")!);
        var lm=Ai.LastSpeed("eval time = 1000.00 ms / 44 tokens ( 22.73 ms per token, 44.00 tokens per second)\nprompt eval time = 1000.00 ms / 99 tokens ( 10.10 ms per token, 99.00 tokens per second)");
        var forge=new Ai();
        var data=JsonNode.Parse("""{"state":{"job_count":1,"sampling_step":4,"sampling_steps":20},"progress":0.2}""")!;
        forge.ForgeReading("test",data,1000);
        data["state"]!["sampling_step"]=8;
        if(native.Model!="test" || !native.Rate.StartsWith("42") || loaded!="model-A" || !lm.Contains("44.00") ||
            !forge.ForgeReading("test",data,3000).Rate.StartsWith("2"))
            throw new Exception("AI telemetry fixture mismatch.");
    }
    static int Start(string[] args)
    {
        bool preview=args.Contains("--preview");
        using var mutex=new Mutex(true,preview?"Local\\WMMTPreview":Recorder.Dashboard,out bool first);
        if(!first)return 0;
        RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
        var app=new Application();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("pack://application:,,,/Theme.xaml")});
        return app.Run(new Desk(preview));
    }
}
