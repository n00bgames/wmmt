using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace WMMT;

internal record Rule(string Path,DateTimeOffset Added,bool Enabled,int Stops=0,DateTimeOffset? Last=null,string? Issue=null);
internal static class AppRules
{
    internal static readonly string FileName=Path.Combine(History.Folder,"blocklist.json");
    static readonly StringComparer Compare=StringComparer.OrdinalIgnoreCase;
    static readonly JsonSerializerOptions Options=new(){WriteIndented=true};
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool QueryFullProcessImageNameW(SafeProcessHandle process,int flags,StringBuilder path,ref int length);
    [DllImport("kernel32",SetLastError=true)]static extern bool TerminateProcess(SafeProcessHandle process,uint exitCode);

    static bool SafePath(string path)
    {
        if(string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") ||
           !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || !Compare.Equals(path,Path.GetFullPath(path)) ||
           path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)+@"\",StringComparison.OrdinalIgnoreCase) ||
           Compare.Equals(path,Environment.ProcessPath))return false;
        var name=Path.GetFileNameWithoutExtension(path);
        return !new[]{"WMMT","MsMpEng","SecurityHealthService","NisSrv","csrss","explorer","svchost",
            "winlogon","lsass","services","smss","dwm","wininit","taskmgr"}.Contains(name,Compare);
    }
    // Hold the same process handle through verification and termination to avoid PID reuse.
    static string Inspect(int id,long? expectedStart,string? match,bool stop)
    {
        using var p=Process.GetProcessById(id);
        if(id<=4 || id==Environment.ProcessId || p.SessionId==0 || p.SessionId!=Session)
            throw new InvalidOperationException("Only apps in your session can be managed.");
        using var h=Native.OpenProcess(stop?0x1001u:0x1000u,false,id);
        if(h.IsInvalid || !Native.GetProcessTimes(h,out long start,out _,out _,out _) ||
           (expectedStart.HasValue && expectedStart.Value!=start) || !Native.OwnProcess(h) ||
           !Native.IsProcessCritical(h,out bool critical) || critical)
            throw new InvalidOperationException("Process identity changed or access is restricted.");
        int length=32768;var buf=new StringBuilder(length);
        if(!QueryFullProcessImageNameW(h,0,buf,ref length))throw new Win32Exception();
        var path=buf.ToString();
        if(!SafePath(path))throw new InvalidOperationException("Windows and protected components are excluded.");
        if(match!=null && !Compare.Equals(path,match))throw new InvalidOperationException("Executable path changed.");
        if(stop && !TerminateProcess(h,1))throw new Win32Exception();
        return path;
    }
    static readonly int Session=Process.GetCurrentProcess().SessionId;
    public static string Target(Row r)
    {
        if(!Controls.Allowed(r))throw new InvalidOperationException("Select a personal app.");
        return Inspect(r.Id,r.Start,null,false);
    }
    public static void Close(Row r,string path)
    {
        if(!Controls.Allowed(r))throw new InvalidOperationException("Select a personal app.");
        Inspect(r.Id,r.Start,path,true);
    }
    public static List<Rule> Read()
    {
        if(!File.Exists(FileName))return [];
        var list=JsonSerializer.Deserialize<List<Rule>>(File.ReadAllBytes(FileName))??throw new InvalidDataException("Invalid blocklist.");
        if(list.Any(r=>r==null || !SafePath(r.Path)) || list.Select(r=>r.Path).Distinct(Compare).Count()!=list.Count)
            throw new InvalidDataException("Invalid blocklist. Review blocklist.json before applying rules.");
        return list;
    }
    static void Change(Func<List<Rule>,bool> update)
    {
        using var mutex=new Mutex(false,@"Local\WMMT.AppRules");
        try{if(!mutex.WaitOne(1500))throw new IOException("Blocklist busy. Try again.");}
        catch(AbandonedMutexException){}
        try
        {
            var list=Read();
            if(!update(list))return;
            Directory.CreateDirectory(History.Folder);
            var temp=FileName+".tmp";
            File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(list,Options));
            File.Move(temp,FileName,true);
        }
        finally{mutex.ReleaseMutex();}
    }
    public static void Set(string path,bool? enabled)
    {
        if(!SafePath(path))throw new InvalidOperationException("Invalid executable path.");
        Change(list=>{
            int i=list.FindIndex(r=>Compare.Equals(r.Path,path));
            if(!enabled.HasValue){if(i>=0)list.RemoveAt(i);}
            else if(i>=0)list[i]=list[i] with{Enabled=enabled.Value,Issue=null};
            else list.Add(new(path,DateTimeOffset.Now,enabled.Value));
            return true;
        });
    }
    internal static Rule Enforce(Rule rule)
    {
        if(!rule.Enabled || !SafePath(rule.Path))return rule;
        var result=rule;
        foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(rule.Path)))
        using(p)
        {
            try
            {
                if(p.SessionId!=Session)continue;
                // A different executable with the same file name must be left alone.
                if(!Compare.Equals(Inspect(p.Id,null,null,false),rule.Path))continue;
                Inspect(p.Id,p.StartTime.ToFileTimeUtc(),rule.Path,true);
                result=result with {Stops=result.Stops+1,Last=DateTimeOffset.Now,Issue=null};
            }
            catch(ArgumentException){}
            catch(Exception e) when(e is InvalidOperationException or Win32Exception)
            {
                result=result with {Issue=e.Message};
            }
        }
        return result;
    }
    internal static void Check()
    {
        if(!File.Exists(FileName))return;
        Change(list=>{
            bool changed=false;
            for(int i=0;i<list.Count;i++)
            {
                var next=Enforce(list[i]);
                if(next!=list[i]){list[i]=next;changed=true;}
            }
            return changed;
        });
    }
    internal static async Task Watch(CancellationToken cancel)
    {
        try
        {
            while(!cancel.IsCancellationRequested)
            {
                try{Check();}catch(Exception e) when(e is not OutOfMemoryException){}
                await Task.Delay(2000,cancel);
            }
        }
        catch(OperationCanceledException){}
    }
}
