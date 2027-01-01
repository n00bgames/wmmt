using System.IO;
using System.Diagnostics;

namespace WMMT;
internal static class RuleChecks
{
    // Run against an isolated disposable child only. Never write the real rule list.
    public static int Run()
    {
        var exe=Path.Combine(AppContext.BaseDirectory,"WmmtProbe"+Guid.NewGuid().ToString("N")[..9]+".exe");
        File.Copy(Environment.ProcessPath!,exe,false);
        try
        {
            using var s=new Sampler();
            Process Child()=>Process.Start(new ProcessStartInfo(exe,"--test-child"){UseShellExecute=false,CreateNoWindow=true})!;
            using var child=Child();
            Thread.Sleep(350);
            var f=s.Sample();
            var row=f.Rows.Single(x=>x.Id==child.Id);
            if(AppRules.Target(row)!=exe)throw new Exception("Path mismatch");
            bool refused=false;
            try{AppRules.Close(row with{Start=row.Start-1},exe);}catch(InvalidOperationException){refused=true;}
            if(!refused || child.HasExited)throw new Exception("Identity guard failed.");
            AppRules.Close(row,exe);
            if(!child.WaitForExit(2000))throw new Exception("Force close failed.");
            using var second=Child();
            Thread.Sleep(350);
            var rule=new Rule(exe,DateTimeOffset.Now,false);
            AppRules.Enforce(rule);
            AppRules.Enforce(rule with{Enabled=true,Path=Path.Combine(Path.GetDirectoryName(exe)!,"another",Path.GetFileName(exe))});
            if(second.HasExited)throw new Exception("Path or pause guard failed.");
            var result=AppRules.Enforce(rule with {Enabled=true});
            if(result.Stops!=1 || !second.WaitForExit(2000))throw new Exception(result.Issue??"Rule failed.");
            return 0;
        }
        catch(Exception ex){File.WriteAllText("rule-check-error.txt",ex.ToString());return 1;}
        finally{try{File.Delete(exe);}catch(IOException){}}
    }
}
