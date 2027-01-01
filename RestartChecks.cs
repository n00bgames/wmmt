using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace WMMT;

// Disposable GUI probes use a uniquely named copy of the app host and never manage user apps.
internal static class RestartChecks
{
    const string TestExe="WMMT_RESTART_PROBE";
    public static bool IsProbe=>Environment.ProcessPath is string exe && exe==Environment.GetEnvironmentVariable(TestExe)
        && Path.GetFileName(exe).StartsWith("WmmtRestartProbe",StringComparison.Ordinal);

    public static int Probe(string[] args)
    {
        using var done=EventWaitHandle.OpenExisting(Path.GetFileNameWithoutExtension(Environment.ProcessPath)!);
        var app=new Application();
        var window=new Window{ShowActivated=false,WindowStyle=WindowStyle.ToolWindow,
            Opacity=0,Width=40,Height=40,Left=-4000,Top=-4000,Title="WMMT disposable test"};
        bool refuse=args.Contains("refuse");
        window.Closing+=(_,e)=>e.Cancel=refuse;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
        var started=Stopwatch.StartNew();
        timer.Tick+=(_,_)=>{
            if(done.WaitOne(0) || started.Elapsed.TotalSeconds>=12)
            {refuse=false;timer.Stop();window.Close();}
        };
        timer.Start();
        return app.Run(window);
    }

    public static int Run()
    {
        string name="WmmtRestartProbe"+Guid.NewGuid().ToString("N")[..9];
        var exe=Path.Combine(AppContext.BaseDirectory,name+".exe");
        using var done=new EventWaitHandle(false,EventResetMode.ManualReset,name);
        File.Copy(Environment.ProcessPath!,exe,false);
        Environment.SetEnvironmentVariable(TestExe,exe);
        try
        {
            using var sampler=new Sampler();
            Row WaitForWindow(Process child)
            {
                if(!SpinWait.SpinUntil(()=>{child.Refresh();return !child.HasExited && child.MainWindowHandle!=0;},4000))
                    throw new Exception("No test window.");
                return sampler.Sample().Rows.Single(r=>r.Id==child.Id);
            }
            Process Start(string arg)=>Process.Start(new ProcessStartInfo(exe,arg){UseShellExecute=false})!;
            using var original=Start("accept");
            var row=WaitForWindow(original);
            if(Restart.Check(row)!=exe || Restart.Eligible(row with{State="Background"}) ||
                Restart.Eligible(row with{GroupSize=2}))throw new Exception("Eligibility check failed.");
            try
            {
                Restart.RunAsync(row with{Start=row.Start-1},exe,default).GetAwaiter().GetResult();
                throw new Exception("Stale PID was accepted.");
            }
            catch(InvalidOperationException){}
            var result=Restart.RunAsync(row,exe,default,4000).GetAwaiter().GetResult();
            if(result.NewPid is not int id || !original.HasExited || id==row.Id)throw new Exception(result.Status);
            using var replacement=Process.GetProcessById(id);
            if(Restart.Check(WaitForWindow(replacement))!=exe)throw new Exception("Wrong replacement.");
            using var stubborn=Start("refuse");
            var veto=WaitForWindow(stubborn);
            var timeout=Restart.RunAsync(veto,exe,default,600).GetAwaiter().GetResult();
            if(timeout.NewPid!=null || stubborn.HasExited || !timeout.Status.Contains("timed out"))
                throw new Exception("Close refusal was ignored.");
            using var cancel=new CancellationTokenSource(300);
            try
            {
                Restart.RunAsync(veto,exe,cancel.Token,3000).GetAwaiter().GetResult();
                throw new Exception("Cancellation was ignored.");
            }
            catch(OperationCanceledException){}
            if(stubborn.HasExited || replacement.HasExited)throw new Exception("Unexpected process exit.");
            done.Set();
            if(!stubborn.WaitForExit(3000) || !replacement.WaitForExit(3000))throw new Exception("Probe cleanup timeout.");
            return 0;
        }
        catch(Exception e){File.WriteAllText("restart-check-error.txt",e.ToString());return 1;}
        finally
        {
            done.Set();
            Environment.SetEnvironmentVariable(TestExe,null);
            for(int i=0;i<30;i++)
            {
                try{File.Delete(exe);break;}catch(IOException){Thread.Sleep(100);}
            }
        }
    }
}
