using System.IO;
using System.Windows;
using System.Windows.Controls;
using static WMMT.Ui;

namespace WMMT;
internal sealed partial class Pane
{
    void Manage(Row row,bool block)
    {
        try
        {
            var path=AppRules.Target(row);
            string warning=block?
                "Force close every current and future instance at this exact path in your session? The recorder checks every two seconds, including after sign-in. Apps can run briefly before closing.":
                $"Force close only PID {row.Id}? Other processes will continue running.";
            warning+=$"\n\n{path}\n\nUnsaved work can be lost.";
            if(block && !Recorder.Active)throw new InvalidOperationException("Turn on Recorder before blocking apps.");
            if(MessageBox.Show(owner,warning,block?"Block "+row.Name:"Force close "+row.Name,
                    MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            if(block){AppRules.Set(path,true);Open("Blocklist");}
            else{AppRules.Close(row,path);owner.Report($"Force close requested   /   {row.Name}   PID {row.Id}");}
        }
        catch(Exception e){owner.Report(e.Message);}
    }
    void RulesPanel()
    {
        var root=new DockPanel();
        var header=T("Blocked applications",17,Ui.Text,true);
        var summary=T("",12,Muted);summary.TextWrapping=TextWrapping.Wrap;summary.Margin=new(0,7,5,10);
        var filter=new TextBox{ToolTip="Search executable name or path"};
        var bar=new DockPanel{Margin=new(0,0,5,12)};
        DockTo(bar,T("Filter   ",13,Muted),Dock.Left);bar.Children.Add(filter);
        DockTo(root,Stack(header,summary,bar),Dock.Top);
        var list=Stack();root.Children.Add(Scroll(list));body.Content=root;
        void Change(Rule rule,bool? enabled)
        {
            if(enabled==true && MessageBox.Show(owner,$"Resume force closing all instances at this path?\n\n{rule.Path}\n\nUnsaved work can be lost.",
                "Resume rule",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try{AppRules.Set(rule.Path,enabled);Refresh();}catch(Exception e){owner.Report(e.Message);}
        }
        refresh=()=>{
            list.Children.Clear();
            try
            {
                var entries=AppRules.Read();
                summary.Text=(Recorder.Active?"Recorder running":"Recorder off  ·  enforcement paused")+
                    $"   /   {entries.Count(r=>r.Enabled)} enabled   /   {entries.Count} rules\nExact paths only. Matching processes may run for about two seconds before closing. Pausing or removing allows future launches.";
                if(entries.Count==0)
                {
                    var empty=T("No rules yet. Select an app in Processes and choose Block app.",13,Muted);
                    empty.TextWrapping=TextWrapping.Wrap;list.Children.Add(Box(empty));return;
                }
                foreach(var rule in entries.Where(r=>r.Path.Contains(filter.Text,StringComparison.OrdinalIgnoreCase)))
                {
                    var title=T(Path.GetFileName(rule.Path),15,rule.Enabled?Gold:Muted,true);
                    var line=new DockPanel();
                    DockTo(line,Line(B(rule.Enabled?"Pause":"Resume",()=>Change(rule,!rule.Enabled)),
                        B("Remove",()=>Change(rule,null))),Dock.Right);
                    line.Children.Add(title);
                    var path=T(rule.Path,12,Muted);path.TextWrapping=TextWrapping.Wrap;path.Margin=new(0,6,0,6);
                    var detail=T($"Added {rule.Added:MMM d HH:mm}   /   {rule.Stops} stopped   /   Last {rule.Last?.ToString("MMM d HH:mm")??"—"}",12,Muted);
                    var card=Stack(line,path,detail);
                    if(rule.Issue!=null)card.Children.Add(T(rule.Issue,12,Coral));
                    var box=Box(card);box.Margin=new(0,0,7,7);list.Children.Add(box);
                }
            }
            catch(Exception e){list.Children.Add(T(e.Message,12,Coral));}
        };
        filter.TextChanged+=(_,_)=>Refresh();
    }
}
