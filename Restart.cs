using System.Diagnostics;
using System.IO;

namespace WMMT;

internal static class Restart
{
    internal static bool Eligible(Row row) => !row.Group && Controls.Allowed(row) &&
        row.State is "Open" or "Active" or "Minimized";

    internal static string Check(Row row)
    {
        if(!Eligible(row))throw new InvalidOperationException("Select the app's main window process.");
        var path=AppRules.Target(row);
        CheckFile(path);
        using var app=Process.GetProcessById(row.Id);
        if(app.MainWindowHandle==0 || Native.Pid(app.MainWindowHandle)!=row.Id)
            throw new InvalidOperationException("This process has no main window to close.");
        return path;
    }

    static void CheckFile(string path)
    {
        if(!File.Exists(path))throw new FileNotFoundException("The executable is no longer available.");
        if(AppRules.Read().Any(r=>r.Enabled && string.Equals(r.Path,path,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Pause the blocklist rule for this app before restarting.");
    }

    // Track exact executable instances, so a self-restarting app is not started twice.
    static HashSet<(int Id,long Start)> Instances(string path,int session)
    {
        var result=new HashSet<(int,long)>();
        foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
        using(p)
        {
            try
            {
                if(p.SessionId==session && string.Equals(p.MainModule?.FileName,path,StringComparison.OrdinalIgnoreCase))
                    result.Add((p.Id,p.StartTime.ToFileTimeUtc()));
            }
            catch(Exception e) when(e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException){}
        }
        return result;
    }

    internal static async Task<(int? NewPid,string Status)> RunAsync(Row row,string path,CancellationToken cancel,int timeoutMs=30000)
    {
        // Revalidate after the confirmation dialog, with the original process handle
        // held until the exit has been observed. Never substitute a same-name process.
        using var app=Process.GetProcessById(row.Id);
        if(!Eligible(row) || !Native.GetProcessTimes(app.SafeHandle,out long created,out _,out _,out _) ||
            created!=row.Start || !string.Equals(Check(row),path,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The selected process changed. Select it again.");
        var before=Instances(path,row.Session);
        cancel.ThrowIfCancellationRequested();
        if(app.HasExited || app.MainWindowHandle==0 || Native.Pid(app.MainWindowHandle)!=row.Id || !app.CloseMainWindow())
            throw new InvalidOperationException("Cannot close the main window. Check for a dialog in the app.");

        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(timeoutMs);
        try { await app.WaitForExitAsync(deadline.Token).ConfigureAwait(false); }
        catch(OperationCanceledException) when(!cancel.IsCancellationRequested)
        {
            return (null,$"{row.Name} is still running. Restart timed out. No second copy was launched.");
        }
        if(app.ExitCode!=0)
            return (null,$"{row.Name} exited with code {app.ExitCode}. WMMT skipped the relaunch.");

        await Task.Delay(400,cancel).ConfigureAwait(false);
        try
        {
            CheckFile(path);
            if(Instances(path,row.Session).Any(instance=>!before.Contains(instance)))
                return (null,$"{row.Name} already started another instance. WMMT skipped the relaunch.");
            cancel.ThrowIfCancellationRequested();
            using var next=Process.Start(new ProcessStartInfo(path){
                UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)!
            })??throw new InvalidOperationException("Windows did not return a process.");
            int pid=next.Id;
            await Task.Delay(450).ConfigureAwait(false);
            if(next.HasExited)
                return (null,$"{row.Name} launched but PID {pid} exited immediately (code {next.ExitCode}).");
            return (pid,$"{row.Name} restarted   /   PID {row.Id} → {pid}");
        }
        catch(Exception e) when(e is not OperationCanceledException)
        {
            throw new InvalidOperationException($"{row.Name} closed. Relaunch failed. {e.Message}",e);
        }
    }
}
