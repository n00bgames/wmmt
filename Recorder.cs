using Microsoft.Win32;
using System.Diagnostics;
using System.IO;

namespace WMMT;

internal static class Recorder
{
    const string Startup=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Value="WMMT Recorder";
    const string Quit=@"Local\WMMT.Recorder.Stop";
    const string Running=@"Local\WMMT.Recorder";
    internal const string Dashboard=@"Local\WMMTDesktop";
    static string Command=>"\""+Environment.ProcessPath+"\" --record";
    static bool Exists(string name)
    {
        if(!Mutex.TryOpenExisting(name,out var handle))return false;
        handle.Dispose();return true;
    }
    public static bool Active=>Exists(Running);
    public static bool Enabled
    {
        get {using var key=Registry.CurrentUser.OpenSubKey(Startup);return key?.GetValue(Value) as string==Command;}
    }
    public static void Configure(bool enable)
    {
        using var key=Registry.CurrentUser.CreateSubKey(Startup);
        var existing=key.GetValue(Value) as string;
        if(existing!=null && existing!=Command)throw new IOException("A different WMMT Recorder entry already exists.");
        if(enable)
        {
            key.SetValue(Value,Command);
            if(!Active)
            {
                try
                {
                    using var child=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--record"){UseShellExecute=false,CreateNoWindow=true});
                    if(child==null || !SpinWait.SpinUntil(()=>Active,4000))throw new IOException("Recorder did not start.");
                }
                catch{if(existing==null)key.DeleteValue(Value,false);throw;}
            }
        }
        else
        {
            key.DeleteValue(Value,false);
            if(EventWaitHandle.TryOpenExisting(Quit,out var signal))using(signal)signal.Set();
        }
    }
    public static int Run()
    {
        using var mutex=new Mutex(true,Running,out bool created);
        if(!created)return 0;
        using var quit=new EventWaitHandle(false,EventResetMode.ManualReset,Quit);
        using var traps=new Traps();
        using var cancel=new CancellationTokenSource();
        var watcher=Task.Run(()=>AppRules.Watch(cancel.Token));
        using var self=Process.GetCurrentProcess();
        self.PriorityClass=ProcessPriorityClass.BelowNormal;
        while(!quit.WaitOne(0))
        {
            // The foreground dashboard is already collecting. Keep just a waiter.
            if(Exists(Dashboard)){quit.WaitOne(3000);continue;}
            try
            {
                using var history=new History(History.FileName);
                using var sampler=new Sampler();
                Frame? last=null;
                while(!Exists(Dashboard) && !quit.WaitOne(0))
                {
                    last=sampler.Sample();
                    history.Record(last);
                    if(quit.WaitOne(10000))break;
                }
                if(last!=null)history.Flush(last.Time.ToUnixTimeSeconds());
            }
            catch(Exception ex)
            {
                try
                {
                    Directory.CreateDirectory(History.Folder);
                    File.WriteAllText(Path.Combine(History.Folder,"recorder-error.txt"),$"{DateTimeOffset.Now:O}  {ex.Message}");
                }catch{}
                quit.WaitOne(30000);
            }
        }
        cancel.Cancel();watcher.Wait(3000);
        return 0;
    }
}
