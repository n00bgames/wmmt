using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static WMMT.Ui;

namespace WMMT;
internal sealed partial class Pane
{
    int epoch;
    void Timeline()
    {
        var root=new DockPanel();body.Content=root;
        var bar=new WrapPanel{Margin=new(0,0,0,8)};
        int hours=24;
        var buttons=new Dictionary<int,Button>();
        var find=new TextBox{Text=AppName,ToolTip="Search recorded executable names"};
        var apps=new ListBox{MaxHeight=120,Background=Ui.Panel,BorderBrush=Edge,Visibility=Visibility.Collapsed};
        var top=new DockPanel();DockTo(top,B("System",()=>{find.Text="";Choose("");}),Dock.Left);
        foreach(bool everything in new[]{true,false})
        {
            var export=B(everything?"Export all":"Export",()=>{});
            export.ToolTip=everything?"Save system and every app for this time range as CSV or JSON":"Save selected history as CSV or JSON";
            export.Click+=async (_,_)=>{if((string)export.Content!="Cancel")await ExportHistory(export,everything,hours);};
            DockTo(top,export,Dock.Right);
        }
        DockTo(top,T("  Find app   ",12,Muted),Dock.Left);
        top.Children.Add(find);
        var title=T("",15,Gold,true);title.Margin=new(0,8,0,6);
        var plotArea=Stack();
        var times=T("",12,Muted);times.Margin=new(0,0,0,8);
        DockTo(root,Stack(bar,top,apps,title,times),Dock.Top);
        root.Children.Add(Scroll(plotArea));
        var names=new List<string>();long last=0;
        void Choose(string name)
        {
            AppName=name;find.Text=name;apps.Visibility=Visibility.Collapsed;last=0;Refresh();
        }
        foreach(var (h,name) in new[]{(1,"1 hour"),(6,"6 hours"),(24,"24 hours"),(168,"7 days"),(720,"30 days")})
        {
            var b=B(name,()=>{hours=h;last=0;Refresh();},h==hours);buttons[h]=b;bar.Children.Add(b);
        }
        void Suggest()
        {
            apps.ItemsSource=names.Where(n=>n.Contains(find.Text,StringComparison.OrdinalIgnoreCase)).ToList();
            apps.Visibility=Visibility.Visible;
        }
        find.GotKeyboardFocus+=(_,_)=>Suggest();
        find.TextChanged+=(_,_)=>Suggest();
        find.KeyDown+=(_,e)=>{
            if(e.Key==System.Windows.Input.Key.Enter)Choose(apps.Items.Count>0?(string)apps.Items[0]:find.Text);
            if(e.Key==System.Windows.Input.Key.Escape)apps.Visibility=Visibility.Collapsed;
        };
        apps.SelectionChanged+=(_,_)=>{if(apps.SelectedItem is string name)Choose(name);};
        refresh=async ()=>{
            if(owner.Db==null || Environment.TickCount64-last<60000 && last!=0)return;
            last=Environment.TickCount64;
            var db=owner.Db;
            int token=++epoch;
            foreach(var (i,b) in buttons)Select(b,hours==i);
            string app=AppName;
            bool system=app=="";
            title.Text=system?"System history":"History   /   "+app;
            times.Text="Reading local samples…";
            try
            {
                var result=await Task.Run(()=>(db.Series(app,hours*60),db.Apps()));
                if(epoch!=token || Mode!="History") return;
                names=result.Item2;
                if(apps.Visibility==Visibility.Visible)Suggest();
                var rows=result.Item1;plotArea.Children.Clear();
                if(rows.Count==0){times.Text="No recordings in this range. Try a longer time window.";return;}
                string Date(long t)=>DateTimeOffset.FromUnixTimeSeconds(t).ToLocalTime().ToString("MMM d HH:mm");
                times.Text=$"{Date(rows[0].Stamp)}   →   {Date(rows[^1].Stamp)}    /    {rows.Count} time "+(rows.Count==1?"bucket":"buckets");
                var legend=T("Recorded peaks by time bucket. Free VRAM shows the minimum. Gaps indicate missing samples.",12,Muted);
                legend.TextWrapping=TextWrapping.Wrap;legend.Margin=new(0,0,0,9);plotArea.Children.Add(legend);
                int[] fields=system?[0,1,2,9,29,30,31,32,33,34,35,36,37,38,24,8,13,14,15,16,17,18,19,25,26,27,10,20,21,22,23,3,4,28]:[0,1,2,29,30,3,4,8,9,11,10,12,5,6,7];
                Brush[] colors=[Gold,Blue,Green,Coral];
                var data=rows.Select(p=>p.Values()).ToList();
                int index=0;
                int width=Math.Max(60,(int)Math.Ceiling(hours*3600d/600));
                foreach(int i in fields)
                {
                    var values=data.Select(a=>a[i]).ToList();if(values.All(x=>x==null))continue;
                    var c=colors[index++%colors.Length];
                    var label=Point.Labels[i];if(!system && i==2)label="Private MiB";
                    var head=new DockPanel();
                    int peak=values.IndexOf(i==24?values.Min():values.Max());
                    DockTo(head,T((i==24?"Low   ":"Peak   ")+N(values[peak],"N2")+"   /   "+Date(rows[peak].Stamp),12,Muted),Dock.Right);
                    head.Children.Add(T(label,13,c,true));
                    var plot=new Plot(c,0,true);
                    var points=new List<double?>();
                    for(int j=0;j<rows.Count;j++)
                    {
                        if(j>0 && rows[j].Stamp-rows[j-1].Stamp>width*2.2)points.Add(null);
                        points.Add(values[j]);
                    }
                    plot.Set(points);
                    plot.MouseMove+=(_,e)=>{
                        var fraction=Math.Clamp(e.GetPosition(plot).X/Math.Max(1,plot.ActualWidth),0,1);
                        var k=(int)Math.Round((points.Count-1)*fraction);
                        var j=k;
                        for(int a=1;a<rows.Count && a<=j;a++)if(rows[a].Stamp-rows[a-1].Stamp>width*2.2)j--;
                        plot.ToolTip=points[k]==null?"No sample":Date(rows[Math.Min(j,rows.Count-1)].Stamp)+"   "+N(points[k],"N2")+"   "+label;
                    };
                    var panel=Box(Stack(head,plot));panel.Margin=new(0,0,8,9);plotArea.Children.Add(panel);
                }
            }
            catch(Exception e){times.Text=e.Message;}
        };
    }
}
