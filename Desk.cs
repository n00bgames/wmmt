using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using static WMMT.Ui;

namespace WMMT;
internal class Desk : Window
{
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint hwnd,int key,ref int value,int size);
    public readonly List<Frame> Frames=new();
    public Frame? Latest=>Frames.LastOrDefault();
    public List<Engine> Engines=new();
    readonly Ai ai=new();
    readonly Grid center=new();
    readonly Pane left,right;
    readonly GridSplitter divider;
    readonly Button split;
    readonly TextBlock status=T("Starting collectors…",12,Muted), issue=T("",12,Gold);
    readonly Tile cpu=new("CPU",Gold,100,true),ram=new("MEMORY",Blue,100,true),file=new("PAGEFILE",Green,100,true),
        gpu=new("GPU",Gold,100,true),vram=new("VRAM",Blue,100,true);
    public History? Db;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(5)};
    Sampler? sampler;
    bool busy,closed,aiBusy;
    CancellationTokenSource? restartWait;
    public int? RestartingPid {get;private set;}
    readonly Button stopWaiting=B("Stop waiting",()=>{});
    readonly bool preview;
    int interval=5;
    public Desk(bool capture)
    {
        preview=capture;
        Title="WMMT   /   Windows Memory Management Tools";
        Icon=new BitmapImage(new Uri("pack://application:,,,/WMMT.ico"));
        FontFamily=new("Segoe UI");FontSize=13;Foreground=Ui.Text;Background=Bg;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Width=Math.Min(1460,SystemParameters.WorkArea.Width-28);Height=Math.Min(904,SystemParameters.WorkArea.Height-30);
        MinHeight=600;MinWidth=940;UseLayoutRounding=true;
        SourceInitialized+=(_,_)=>{int dark=1;DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,20,ref dark,4);};
        var root=new DockPanel{Margin=new(20,14,14,12),Background=Bg};
        var head=new DockPanel{Margin=new(0,0,2,15)};
        split=B("Single view",()=>SetSplit(!Split));
        var frequency=B("5 s  ▾",()=>{});
        frequency.Click+=(_,_)=>{
            interval=interval==3?5:interval==5?10:interval==10?1:3;
            frequency.Content=interval+" s  ▾";
            timer.Interval=TimeSpan.FromSeconds(interval);
        };
        frequency.ToolTip="Cycle refresh interval   1 / 3 / 5 / 10 seconds";
        var record=B("Recorder",()=>{});
        void State()
        {
            bool on=Recorder.Enabled&&Recorder.Active;
            record.Content=on?"Recorder on":"Recorder off";
            record.Foreground=on?Green:Muted;
        }
        State();
        record.ToolTip="Record in the background when the window closes and at sign-in. Click to change.";
        record.Click+=(_,_)=>{
            bool enable=!Recorder.Enabled || !Recorder.Active;
            string question=enable?"Start WMMT Recorder now and at your Windows sign-in? It records local metrics for 30 days, listens for local SNMP traps and enforces enabled blocklist rules. Matching apps can lose unsaved work.":"Stop the recorder, blocklist enforcement and local SNMP listener and remove WMMT Recorder from sign-in? Existing rules and data stay on this PC. The dashboard continues recording while open.";
            if(MessageBox.Show(this,question,"Background recorder",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try{Recorder.Configure(enable);State();}catch(Exception e){Report(e.Message);}
        };
        DockTo(head,Line(record,frequency,B("Swap",Swap),split,B("Save snapshot",Save,true)),Dock.Right);
        var logo=new UniformGrid{Columns=4,Width=37,Height=30,Margin=new(0,0,11,0)};
        foreach(int h in new[]{12,24,17,30})logo.Children.Add(new Border{Height=h,Background=Gold,Margin=new(1.5,0,1.5,0),CornerRadius=new(1),VerticalAlignment=VerticalAlignment.Bottom});
        var brand=new DockPanel();DockTo(brand,Line(logo,T("WMMT",24,Ui.Text,true)),Dock.Left);
        brand.Children.Add(T("    /    Windows Memory Management Tools",14,Muted));head.Children.Add(brand);
        DockTo(root,head,Dock.Top);
        var strip=new UniformGrid{Columns=5,Margin=new(0,0,0,8)};
        foreach(var tile in new[]{cpu,ram,file,gpu,vram})strip.Children.Add(tile);
        DockTo(root,strip,Dock.Top);
        var foot=new DockPanel{Margin=new(0,12,8,0)};
        stopWaiting.Visibility=Visibility.Collapsed;
        stopWaiting.ToolTip="Skip relaunch. A close request already sent to the app cannot be withdrawn.";
        stopWaiting.Click+=(_,_)=>restartWait?.Cancel();
        DockTo(foot,stopWaiting,Dock.Right);
        DockTo(foot,issue,Dock.Right);foot.Children.Add(status);DockTo(root,foot,Dock.Bottom);
        left=new(this,"Processes");right=new(this,"GPU");
        PreviewKeyDown+=(_,e)=>{
            if(e.Key!=System.Windows.Input.Key.F || System.Windows.Input.Keyboard.Modifiers!=System.Windows.Input.ModifierKeys.Control)return;
            e.Handled=true;
            var pane=Split && right.Mode=="Processes" && (right.IsKeyboardFocusWithin || left.Mode!="Processes")?right:left;
            pane.FindProcess();
        };
        center.ColumnDefinitions.Add(new(){Width=new(1.18,GridUnitType.Star)});
        center.ColumnDefinitions.Add(new(){Width=new(13)});
        center.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        divider=new(){Width=5,HorizontalAlignment=HorizontalAlignment.Center,Background=Raised,ShowsPreview=true,
            ResizeBehavior=GridResizeBehavior.PreviousAndNext,ResizeDirection=GridResizeDirection.Columns};
        Grid.SetColumn(divider,1);Grid.SetColumn(right,2);
        center.Children.Add(left);center.Children.Add(divider);center.Children.Add(right);
        SetSplit(true);
        root.Children.Add(center);Content=Box(root,0,Bg);
        timer.Tick+=(_,_)=>Tick();
        Loaded+=(_,_)=>{timer.Start();Tick();};
        StateChanged+=(_,_)=>{if(WindowState!=WindowState.Minimized)Tick();};
        Closed+=(_,_)=>{closed=true;restartWait?.Cancel();timer.Stop();if(!busy)Cleanup();};
    }
    public async void RestartApp(Row row)
    {
        if(RestartingPid!=null)return;
        try
        {
            var path=Restart.Check(row);
            string message=$"Close {row.Name} (PID {row.Id}) and reopen it?\n\n{path}\n\n"+
                "Respond to any save prompts in the app. WMMT waits up to 30 seconds and never forces it to quit. "+
                "The executable will start with no arguments. The app controls which windows and documents return.";
            if(MessageBox.Show(this,message,"Restart application",MessageBoxButton.YesNo,
                MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            using var wait=new CancellationTokenSource();
            restartWait=wait;
            RestartingPid=row.Id;
            stopWaiting.Visibility=Visibility.Visible;
            Report($"Waiting for {row.Name} to exit. Check the app for save prompts.");
            left.Refresh();if(Split)right.Refresh();
            var result=await Task.Run(()=>Restart.RunAsync(row,path,wait.Token));
            if(!closed)Report(result.Status);
        }
        catch(OperationCanceledException){if(!closed)Report("Stopped waiting. WMMT will not reopen the app.");}
        catch(Exception e){if(!closed)Report(e.Message);}
        finally
        {
            if(RestartingPid!=null)
            {
                RestartingPid=null;restartWait=null;
                stopWaiting.Visibility=Visibility.Collapsed;
                if(!closed){left.Refresh();if(Split)right.Refresh();Tick();}
            }
        }
    }
    bool Split=>right.Visibility==Visibility.Visible;
    void SetSplit(bool on)
    {
        right.Visibility=divider.Visibility=on?Visibility.Visible:Visibility.Collapsed;
        center.ColumnDefinitions[0].MinWidth=on?410:0;
        center.ColumnDefinitions[1].Width=new(on?13:0);
        center.ColumnDefinitions[2].MinWidth=on?410:0;
        center.ColumnDefinitions[2].Width=on?new GridLength(1,GridUnitType.Star):new GridLength(0);
        split.Content=on?"Single view":"Split view";
        if(on)right.Refresh();
    }
    public void ShowHistory(Pane from,string app)
    {
        var target=!Split?from:from==left?right:left;
        target.Open("History",app);
    }
    void Swap()
    {
        var (a,b)=(left.Mode,right.Mode);
        var (x,y)=(left.AppName,right.AppName);
        left.Open(b,y);right.Open(a,x);
    }
    void Save()
    {
        if(Latest==null)return;
        try
        {
            string folder=Path.Combine(History.Folder,"Snapshots");Directory.CreateDirectory(folder);
            var path=Path.Combine(folder,$"WMMT-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(new{latest=Latest,recent=Frames.Select(f=>f with{Rows=[]})}));
            MessageBox.Show(this,path,"Snapshot saved",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        catch(Exception e){Report(e.Message);}
    }
    public void Report(string message){issue.Text=message;issue.ToolTip=message;issue.MaxWidth=480;}
    public async void RefreshAi()
    {
        if(aiBusy || closed || WindowState==WindowState.Minimized || (left.Mode!="AI" && (!Split ||right.Mode!="AI")))return;
        aiBusy=true;
        try
        {
            Engines=await Task.Run(ai.Read);
            if(left.Mode=="AI")left.Refresh();
            if(Split && right.Mode=="AI")right.Refresh();
        }
        catch(Exception e){Report(e.Message);}
        finally{aiBusy=false;}
    }
    async void Tick()
    {
        if(busy||closed)return;
        busy=true;
        bool minimized=WindowState==WindowState.Minimized;
        timer.Interval=TimeSpan.FromSeconds(minimized?10:interval);
        try
        {
            string? error=null;
            var f=await Task.Run(()=>{
                sampler??=new();
                var frame=sampler.Sample();
                try {Db??=new(preview?":memory:":History.FileName);Db.Record(frame);}
                catch(Exception e){error=e.Message;}
                return frame;
            });
            if(closed)return;
            if(error!=null)Report("History paused  ·  "+error);
            if(Frames.Count>0)Frames[^1]=Frames[^1] with {Rows=[]};
            Frames.Add(f);
            if(Frames.Count>100) Frames.RemoveAt(0);
            if(minimized)return;
            cpu.Update(Pct(f.Cpu),$"{f.Rows.Count} processes",Frames.Select(z=>z.Cpu));
            ram.Update(N((f.Total-f.Available)/1073741824d,"N1"," GiB"),N(f.Available/1073741824d,"N1"," GiB available"),Frames.Select(z=>(double?)(100d-100d*z.Available/z.Total)));
            file.Update(Gi(f.FileUsed),N(f.FileSize/1073741824,"N0"," GiB allocated"),Frames.Select(z=>z.FileSize>0?100*z.FileUsed/z.FileSize:null));
            gpu.Update(Pct(f.Gpu.Busy),N(f.Gpu.Temp,"N0"," °C")+"   "+N(f.Gpu.Power,"N0"," W"),Frames.Select(z=>z.Gpu.Busy));
            vram.Update(Gi(f.Gpu.Used),N(f.Gpu.Free/1073741824,"N1"," GiB free"),Frames.Select(z=>z.Gpu.Capacity>0?100*z.Gpu.Used/z.Gpu.Capacity:null));
            left.Refresh();if(Split)right.Refresh();RefreshAi();
            int alerts=f.Rows.Count(r=>r.Flag);
            status.Text=$"●   {f.Time:HH:mm:ss}    /    {(error==null?"30-day history":"Live only")}    /    {f.Handles:N0} handles    /    Foreground   {f.Foreground}   {N(f.ProbeMs,"N1"," ms")}"+
                (alerts>0?$"    /    {alerts} unusual GPU readings":"");
            if(preview && Frames.Count==2)
            {
                timer.Stop();
                await Dispatcher.InvokeAsync(()=>Capture("dashboard"),DispatcherPriority.ApplicationIdle);
                left.Open("Network");right.Open("History");RefreshAi();
                await Task.Delay(1100);
                await Dispatcher.InvokeAsync(()=>Capture("panels"),DispatcherPriority.ApplicationIdle);
                left.Open("Processes");right.Open("Blocklist");
                await Dispatcher.InvokeAsync(()=>Capture("controls"),DispatcherPriority.ApplicationIdle);
                right.FindProcess("firefox.exe");
                await Dispatcher.InvokeAsync(()=>Capture("processes"),DispatcherPriority.ApplicationIdle);
                Close();
            }
        }
        catch(Exception ex){Report(ex.Message);if(preview){File.WriteAllText("preview-error.txt",ex.ToString());Close();}}
        finally{busy=false;if(closed)Cleanup();}
    }
    void Capture(string name)
    {
        UpdateLayout();var image=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render((FrameworkElement)Content);
        using var stream=File.Create(name+".png");
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(image));enc.Save(stream);
    }
    void Cleanup()
    {
        sampler?.Dispose();
        try {if(Latest!=null)Db?.Flush(Latest.Time.ToUnixTimeSeconds());}catch{}
        Db?.Dispose();
    }
}
