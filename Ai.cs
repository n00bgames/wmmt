using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WMMT;

internal record Engine(string Provider,string Model,string State,string Rate,string Detail);
internal sealed class Ai
{
    static readonly HttpClient client=new(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false,UseCookies=false})
        {Timeout=TimeSpan.FromMilliseconds(1100),MaxResponseContentBufferSize=4*1024*1024};
    static readonly string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static int Port(string name,int fallback)=>int.TryParse(Environment.GetEnvironmentVariable(name),out int n) && n is >0 and <=65535?n:fallback;
    static async Task<JsonNode?> Get(int port,string path,string? key=null)
    {
        using var req=new HttpRequestMessage(HttpMethod.Get,$"http://127.0.0.1:{port}/{path}");
        if(!string.IsNullOrWhiteSpace(key)) req.Headers.Authorization=new("Bearer",key);
        using var response=await client.SendAsync(req);
        return response.IsSuccessStatusCode?JsonNode.Parse(await response.Content.ReadAsByteArrayAsync()):null;
    }
    static double? Number(JsonNode? node)=>double.TryParse(node?.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var v)&&double.IsFinite(v)?v:null;
    static string Rate(double? n)=>n!=null?$"{n:N1} tk/s":"—";
    internal static Engine Strata(JsonNode data)
    {
        var live=data["live"];
        string state=live?["state"]?.ToString()??"Unknown";
        bool running=state=="generating";
        var last=(data["requests"] as JsonArray)?.FirstOrDefault();
        var speed=Number(running?live?["tok_s"]:last?["decode_tok_s"]);
        string detail=running?$"{live?["generated"]} tokens generated  ·  queue {live?["queued"]??0}":
            state=="reading"?"Prompt input  "+Rate(Number(live?["prefill_tok_s_mean"])):"Most recent completed request";
        return new("STRATA",state=="unloaded"?"No model loaded":data["engine"]?["model"]?.ToString()??"Local engine",
            state,running?Rate(speed):speed!=null?"Last  "+Rate(speed):"—",detail);
    }
    // Refuse to send a transient instance token to a stale port reused by an unrelated app.
    [DllImport("iphlpapi")] static extern uint GetExtendedTcpTable(nint buffer,ref int size,bool sort,int family,int tableClass,uint reserved);
    static bool StrataOwner(int port)
    {
        int size=0;
        GetExtendedTcpTable(0,ref size,false,2,3,0);
        if(size<4 || size>4194304)return false;
        var buffer=Marshal.AllocHGlobal(size);
        try
        {
            if(GetExtendedTcpTable(buffer,ref size,false,2,3,0)!=0) return false;
            int count=Marshal.ReadInt32(buffer);
            for(int i=0;i<count;i++)
            {
                var row=buffer+4+i*24;
                if(Marshal.ReadByte(row,8)*256+Marshal.ReadByte(row,9)!=port || Marshal.ReadInt32(row,4)!=0x0100007f) continue;
                using var p=Process.GetProcessById(Marshal.ReadInt32(row,20));
                string path=p.MainModule?.FileName??"";
                return path.Contains(@"\Programs\Strata\",StringComparison.OrdinalIgnoreCase)||
                    path.StartsWith(Path.Combine(home,@".strata\"),StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
        finally{Marshal.FreeHGlobal(buffer);}
    }
    static async Task<List<Engine>> NativeEngines(HashSet<int> ports)
    {
        var engines=new List<Engine>();
        string dir=Path.Combine(home,@".strata\data\native-instances");
        string fallback="No native instance";
        if(Directory.Exists(dir))
        foreach(var path in Directory.EnumerateFiles(dir,"*.json").Take(32))
        {
            try
            {
                if(new FileInfo(path).Length>1048576) continue;
                var config=JsonNode.Parse(await File.ReadAllBytesAsync(path));
                int port=config?["port"]?.GetValue<int>()??0;
                if(!ports.Contains(port))continue;
                fallback="Instance detected  ·  metrics unavailable";
                if(!StrataOwner(port)) continue;
                var data=await Get(port,"metrics",config?["api_key"]?.ToString());
                if(data?["live"]!=null) engines.Add(Strata(data));
            }
            catch(Exception) { }
        }
        if(engines.Count==0) engines.Add(new("STRATA",fallback,"Offline","—","Automatic discovery of local STRATA engines"));
        return engines;
    }
    static readonly Regex speedPattern=new(@"(?<!prompt )\beval time\s*=\s*[\d.]+ ms\s*/\s*\d+ tokens?\s*\([^)\r\n]{1,80}?\s([\d.]+) tokens per second\)",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(80));
    internal static string LastSpeed(string text)
    {
        var matches=speedPattern.Matches(text);
        return matches.Count==0?"—":"Last  "+matches[^1].Groups[1].Value+" tk/s";
    }
    string cachedLog="",cachedRate="—";
    DateTime cachedTime;
    string LogRate()
    {
        try
        {
            string dir=Path.Combine(home,@".lmstudio\server-logs");
            if(!Directory.Exists(dir))return "—";
            var file=new DirectoryInfo(dir).GetDirectories().OrderByDescending(d=>d.Name).Take(2)
                .SelectMany(d=>d.EnumerateFiles("*.log")).MaxBy(f=>f.LastWriteTimeUtc);
            if(file==null || DateTime.UtcNow-file.LastWriteTimeUtc>TimeSpan.FromMinutes(10))return "—";
            if(file.FullName!=cachedLog || file.LastWriteTimeUtc!=cachedTime)
            {
                using var stream=file.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                stream.Position=Math.Max(0,stream.Length-131072);
                using var reader=new StreamReader(stream);
                cachedRate=LastSpeed(reader.ReadToEnd());
                cachedLog=file.FullName;cachedTime=file.LastWriteTimeUtc;
            }
            return cachedRate;
        }
        catch {return "—";}
    }
    internal static string Loaded(JsonNode data)
    {
        var list=new List<string>();
        foreach(var model in data["models"]!.AsArray())
            if(model?["loaded_instances"] is JsonArray instances)
                foreach(var item in instances)
                    list.Add(item?["id"]?.ToString()??model["key"]?.ToString()??"Loaded");
        return string.Join("  •  ",list);
    }
    async Task<Engine> Lm(HashSet<int> ports)
    {
        int port=Port("WMMT_LM_PORT",1234);
        try
        {
            if(ports.Contains(port) && await Get(port,"api/v1/models") is {} data)
            {
                var names=Loaded(data);
                string rate=names==""?"—":LogRate();
                return new("LM Studio",names==""?"No model loaded":names,"Connected",rate,
                    rate=="—"?"Waiting for a server decode timing":$"Last server decode across all models  ·  log updated {cachedTime.ToLocalTime():HH:mm:ss}");
            }
        }
        catch{}
        return new("LM Studio","Local API unavailable","Offline","—",$"Local server  ·  127.0.0.1:{port}");
    }
    (long Time,double Step,string? Job)? prev;
    internal Engine ForgeReading(string model,JsonNode data,long now)
    {
        var state=data["state"];
        bool active=Number(state?["job_count"])>0;
        double step=Number(state?["sampling_step"])??0;
        string? job=state?["job_timestamp"]?.ToString()+"-"+state?["job_no"]?.ToString();
        string rate="—";
        if(active && prev is {} p && p.Job==job && step>p.Step && now-p.Time is >0 and <12000)
            rate=$"{(step-p.Step)*1000/(now-p.Time):N2} it/s";
        if(!active)prev=null;
        else if(prev==null || prev.Value.Job!=job || prev.Value.Step!=step || now-prev.Value.Time>=12000)prev=(now,step,job);
        string detail=active?$"Step {step} / {state?["sampling_steps"]}  ·  ETA {Number(data["eta_relative"]):N0} s":"Selected checkpoint  ·  residency unconfirmed";
        return new("Forge Neo",model,active?$"{Number(data["progress"]):P0}":"Idle",rate,detail);
    }
    async Task<Engine> Forge(HashSet<int> ports)
    {
        int port=Port("WMMT_FORGE_PORT",7860);
        try
        {
            if(ports.Contains(port) && await Get(port,"sdapi/v1/options") is {} options &&
                await Get(port,"sdapi/v1/progress?skip_current_image=true") is {} progress)
                return ForgeReading(options["sd_model_checkpoint"]?.ToString()??"No checkpoint reported",progress,Environment.TickCount64);
        }
        catch{}
        prev=null;
        return new("Forge Neo","Local API unavailable","Offline","—",$"Requires Forge --api  ·  127.0.0.1:{port}");
    }
    public async Task<List<Engine>> Read()
    {
        var ports=IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(x=>x.Port).ToHashSet();
        var native=NativeEngines(ports);var lm=Lm(ports);var forge=Forge(ports);
        var result=await native;result.Add(await lm);result.Add(await forge);return result;
    }
}
