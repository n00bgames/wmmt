using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static WMMT.Ui;

namespace WMMT;
internal sealed partial class Pane
{
    static string Rate(double? mbps)=>mbps switch {
        null=>"—",>=1000=>N(mbps/1000,"N2"," Gbps"),>=1=>N(mbps,"N2"," Mbps"),
        >=0.001=>N(mbps*1000,"N1"," Kbps"),_=>N(mbps*1000000,"N0"," bps")};
    static string Speed(Link l)=>!l.Up?"Disconnected":l.RxSpeed==l.TxSpeed?Rate(l.RxSpeed):$"↓ {Rate(l.RxSpeed)}   ↑ {Rate(l.TxSpeed)}";
    void NetworkPanel()
    {
        var stack=Stack();
        body.Content=Scroll(stack);
        var linkViews=new List<Action<NetworkSample>>();
        void Card(bool wifi)
        {
            Link? Find(NetworkSample n)=>wifi?n.Wlan:n.Ethernet;
            var name=T("",16,Ui.Text,true);
            var speed=T("",14,Gold,true);
            var title=new DockPanel();DockTo(title,speed,Dock.Right);title.Children.Add(name);
            var chip=T("",12,Muted);chip.Margin=new(0,3,0,9);
            var down=T("",17,Blue,true);var up=T("",17,Green,true);
            var rx=new Plot(Blue);var tx=new Plot(Green);
            var pane=new UniformGrid{Columns=2};
            pane.Children.Add(Stack(down,rx));pane.Children.Add(Stack(up,tx));
            var footer=T("",12,Muted);footer.Margin=new(0,7,0,0);
            var box=Box(Stack(title,chip,pane,footer));box.Margin=new(0,0,7,9);stack.Children.Add(box);
            linkViews.Add(net=>{
                var l=Find(net);
                name.Text=l?.Name??(wifi?"Wi-Fi":"Ethernet");
                speed.Text=l==null?"Unavailable":Speed(l);
                speed.Foreground=l?.Up==true?Gold:Muted;
                chip.Text=l?.Description??"No hardware adapter found";chip.ToolTip=chip.Text;
                down.Text="↓   "+Rate(l?.Down);up.Text="↑   "+Rate(l?.Upload);
                rx.Set(owner.Frames.Select(f=>f.Network.Links.Find(x=>x.Id==l?.Id)?.Down));
                tx.Set(owner.Frames.Select(f=>f.Network.Links.Find(x=>x.Id==l?.Id)?.Upload));
                footer.Text=l?.Up==true?$"Link use  ↓ {N(l.RxPct,"N2","%")}    ↑ {N(l.TxPct,"N2","%")}     /     Errors  {l.Errors:N0}     Drops  {l.Discards:N0}":
                    "Waiting for a link";
            });
        }
        Card(false);Card(true);
        var apps=Stack();
        var enable=B("Enable app rates",()=>{});
        enable.Click+=(_,_)=>{
            try
            {
                if((string)enable.Content=="Stop app rates")TrafficBridge.Stop();
                else TrafficBridge.Start();
                owner.Report("Waiting for the next network sample");
            }
            catch(Exception ex){owner.Report(ex.Message);}
        };
        enable.ToolTip="Windows approval required. Counts TCP and UDP bytes by PID until stopped or sign-out.";
        var status=T("",13,Gold,true);var apphead=new DockPanel();DockTo(apphead,enable,Dock.Right);apphead.Children.Add(status);
        var netInfo=T("",12,Muted);netInfo.TextWrapping=TextWrapping.Wrap;netInfo.Margin=new(0,6,0,5);
        var group=Box(Stack(apphead,netInfo,apps));group.Margin=new(0,0,7,9);stack.Children.Add(group);
        var trapStatus=T("",13,Gold,true);
        var trapHead=new DockPanel();
        DockTo(trapHead,B("Send test",()=>owner.Report(Traps.Test()?"Test requested  ·  check the next sample":"Start the background recorder first")),Dock.Right);
        trapHead.Children.Add(trapStatus);
        var notes=Stack();
        var snmp=Box(Stack(trapHead,notes));snmp.Margin=new(0,0,7,9);stack.Children.Add(snmp);
        var other=Stack();stack.Children.Add(other);
        static TextBlock Field(string value,Brush color)
        {
            var text=T(value,12,color);text.Width=105;text.TextAlignment=TextAlignment.Right;return text;
        }
        void Band(StackPanel list,string key,double? incoming,double? outgoing)
        {
            var row=new DockPanel{Margin=new(0,4,0,4)};
            DockTo(row,Field("↑ "+Rate(outgoing),Green),Dock.Right);
            DockTo(row,Field("↓ "+Rate(incoming),Blue),Dock.Right);
            var label=T(key);label.ToolTip=key;row.Children.Add(label);list.Children.Add(row);
        }
        refresh=()=>{
            var f=owner.Latest!;var n=f.Network;
            foreach(var show in linkViews)show(n);
            bool enabled=n.State=="TCP + UDP";
            status.Text=enabled?"Top apps   /   TCP + UDP":n.State;
            enable.Content=enabled?"Stop app rates":"Enable app rates";
            netInfo.Text=enabled?"All interfaces, including loopback. Counts may differ from adapter totals.":
                "Enable per-app upload and download for this session with Windows approval.";
            apps.Children.Clear();
            if(enabled)
            {
                foreach(var a in f.Rows.Where(r=>r.DownMbps+r.UpMbps>0).GroupBy(r=>r.Name)
                    .OrderByDescending(g=>g.Sum(x=>x.DownMbps+x.UpMbps)).Take(8))
                    Band(apps,a.Key,a.Sum(x=>x.DownMbps),a.Sum(x=>x.UpMbps));
                if(apps.Children.Count==0)apps.Children.Add(T("No attributed traffic this interval",12,Muted));
            }
            var log=Traps.Read();
            trapStatus.Text="SNMP   /   "+log.Status;
            notes.Children.Clear();
            if(log.Recent.Count==0)notes.Children.Add(T("Waiting for local v1 or v2c traps",12,Muted));
            foreach(var note in log.Recent)
            {
                var line=T($"{note.Time:MMM d HH:mm:ss}   {note.Version}   {note.Event}   ·   {note.Oid}",12,Muted);
                line.ToolTip=line.Text;notes.Children.Add(line);
            }
            other.Children.Clear();other.Children.Add(T("Other active interfaces",13,Muted,true));
            foreach(var l in n.Links.Where(l=>l.Up && l!=n.Wlan && l!=n.Ethernet))Band(other,l.Name+"   /   "+Speed(l),l.Down,l.Upload);
        };
    }
}
