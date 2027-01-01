using System.IO;
using System.Text;
using System.Text.Json;
using System.Globalization;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using static WMMT.Ui;

namespace WMMT;
internal partial class History
{
    internal static readonly string[] Headers=[
        "cpu_pct","resident_mib","commit_or_private_mib","handles","threads","read_mib_s","write_mib_s","other_ops_s",
        "gpu_pct","dedicated_mib","shared_mib","local_mib","gpu_commit_mib","engine_3d_pct","compute_pct","copy_pct",
        "encode_pct","decode_pct","power_w","temperature_c","pagefile_mib","pages_in_s","pages_out_s","ui_probe_ms",
        "vram_free_mib","graphics_mhz","memory_mhz","memory_busy_pct","nonpaged_mib",
        "down_mbps","up_mbps","ethernet_down_mbps","ethernet_up_mbps","ethernet_rx_link_mbps","ethernet_tx_link_mbps",
        "wifi_down_mbps","wifi_up_mbps","wifi_rx_link_mbps","wifi_tx_link_mbps"];
    static string CsvField(string value)
    {
        if(value.Length>0 && ("+-=@".Contains(value.TrimStart().FirstOrDefault()) || char.IsControl(value[0])))value="'"+value;
        return "\""+value.Replace("\"","\"\"")+"\"";
    }
    internal long Export(Stream stream,bool json,string? app,int hours,CancellationToken cancel,IProgress<long>? progress=null)
    {
        var until=DateTimeOffset.UtcNow;
        var since=until.AddHours(-hours);
        var filter=app==null?"":$"AND app={Quote(app)}";
        var sql=$"SELECT stamp,app,{string.Join(',',Columns)} FROM samples WHERE stamp BETWEEN {since.ToUnixTimeSeconds()} AND {until.ToUnixTimeSeconds()} {filter} ORDER BY stamp";
        using var csv=json?null:new StreamWriter(stream,new UTF8Encoding(true),65536,true);
        using var writer=json?new Utf8JsonWriter(stream):null;
        if(writer!=null)
        {
            writer.WriteStartObject();
            writer.WriteString("from_utc",since);writer.WriteString("to_utc",until);
            writer.WriteString("aggregation","One-minute peaks, minimum free VRAM. First and last intervals may be shorter.");
            writer.WriteStartArray("records");
        }
        else csv!.WriteLine("timestamp_utc,scope,app,"+string.Join(",",Headers));
        long count=0,previous=0;
        string time="";
        Exec(sql,row=>{
            cancel.ThrowIfCancellationRequested();
            long stamp=long.Parse(row[0]!,CultureInfo.InvariantCulture);
            if(stamp!=previous)
            {
                previous=stamp;time=DateTimeOffset.FromUnixTimeSeconds(stamp).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
            }
            string name=row[1]!;
            string scope=name==""?"system":"app";
            if(writer!=null)
            {
                writer.WriteStartObject();
                writer.WriteString("timestamp_utc",time);writer.WriteString("scope",scope);
                writer.WriteString("app",name);
                for(int i=0;i<Headers.Length;i++)
                    if(row[i+2] is string s)writer.WriteNumber(Headers[i],double.Parse(s,CultureInfo.InvariantCulture));
                writer.WriteEndObject();
                if(writer.BytesPending>=65536)writer.Flush();
            }
            else
            {
                csv!.Write(time);csv.Write(',');csv.Write(scope);csv.Write(',');csv.Write(CsvField(name));
                for(int i=2;i<row.Length;i++){csv.Write(',');csv.Write(row[i]);}
                csv.WriteLine();
            }
            if(++count%10000==0)progress?.Report(count);
        });
        writer?.WriteEndArray();writer?.WriteEndObject();
        return count;
    }
}
internal partial class Pane
{
    async Task ExportHistory(Button button,bool all,int hours)
    {
        string? app=all?null:AppName;
        string scope=all?"all data":AppName==""?"system":AppName;
        var dlg=new SaveFileDialog{Title=$"Export {scope}  /  Last {hours} hours",
            FileName=$"WMMT-{(all?"all":app==""?"system":"app")}-{hours}h-{DateTime.Now:yyyyMMdd-HHmmss}",
            Filter="CSV spreadsheet (*.csv)|*.csv|JSON document (*.json)|*.json",AddExtension=true,OverwritePrompt=true};
        if(dlg.ShowDialog(owner)!=true)return;
        string path=dlg.FileName;
        string ext=Path.GetExtension(path).ToLowerInvariant();
        if(ext is not (".csv" or ".json")){owner.Report("Choose a .csv or .json file.");return;}
        var cancel=new CancellationTokenSource();
        string temp=path+"."+Guid.NewGuid().ToString("N")+".part";
        var old=button.Content;
        void Stop(object? sender,RoutedEventArgs e)=>cancel.Cancel();
        button.Content="Cancel";button.Click+=Stop;
        owner.Report("Exporting "+scope+"…");
        var progress=new Progress<long>(n=>owner.Report($"Exporting   {n:N0} rows…"));
        void Closing(object? sender,EventArgs e)=>cancel.Cancel();
        owner.Closed+=Closing;
        try
        {
            long count=await Task.Run(()=>{
                using var data=new History(History.FileName,true);
                using var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.SequentialScan);
                return data.Export(stream,ext==".json",app,hours,cancel.Token,progress);
            });
            cancel.Token.ThrowIfCancellationRequested();
            File.Move(temp,path,true);
            owner.Report($"Saved {count:N0} rows   ·   {path}");
        }
        catch(OperationCanceledException){owner.Report("Export canceled.");}
        catch(Exception ex){owner.Report("Export failed   ·   "+ex.Message);}
        finally
        {
            button.Click-=Stop;button.Content=old;owner.Closed-=Closing;cancel.Dispose();
            try {File.Delete(temp);}catch{}
        }
    }
}
