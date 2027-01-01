using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Input;
using static WMMT.Ui;

namespace WMMT;
internal sealed partial class Pane : DockPanel
{
    // Keep realized cells and the scroll position when sort order and samples change.
    sealed class Slot(Row value) : INotifyPropertyChanged
    {
        public Row Value { get; private set; }=value;
        public event PropertyChangedEventHandler? PropertyChanged;
        static readonly PropertyChangedEventArgs Changed=new(nameof(Value));
        public void Set(Row row)
        {
            if(row==Value)return;
            Value=row;
            PropertyChanged?.Invoke(this,Changed);
        }
    }
    readonly Desk owner;
    readonly Dictionary<string,Button> tabs=new();
    readonly ContentControl body=new();
    public string Mode="";
    public string AppName="";
    Action? refresh;
    readonly HashSet<string> expandedApps=new(StringComparer.OrdinalIgnoreCase);
    bool groupApps=true;
    string processQuery="";
    TextBox? processSearch;
    public void FindProcess(string? text=null)
    {
        if(Mode!="Processes")Open("Processes");
        if(text!=null)processSearch!.Text=text;
        processSearch!.Focus();processSearch.SelectAll();
    }
    public Pane(Desk desk,string initial)
    {
        owner=desk;
        var nav=new WrapPanel{Margin=new(0,0,0,10)};
        foreach(var s in new[]{"Processes","Memory","GPU","Network","AI","History","Blocklist"})
        {
            var b=B(s,()=>Open(s));b.Padding=new(9,7,9,7);b.Margin=new(0,0,4,3);
            tabs[s]=b;nav.Children.Add(b);
        }
        DockTo(this,nav,Dock.Top);Children.Add(body);Open(initial);
    }
    public void Open(string mode,string app="")
    {
        Mode=mode;AppName=app;
        foreach(var (key,btn) in tabs)Select(btn,key==mode);
        refresh=null;
        switch(mode)
        {
            case "Processes": Processes();break;
            case "GPU":Sensors(true);break;
            case "Network":NetworkPanel();break;
            case "Blocklist":RulesPanel();break;
            case "Memory":Sensors(false);break;
            case "History":Timeline();break;
            case "AI":AiPanel();if(owner.Latest!=null)owner.RefreshAi();break;
        }
        Refresh();
    }
    public void Refresh(){if(owner.Latest!=null)refresh?.Invoke();}
    void Processes()
    {
        var root=new DockPanel();
        var search=processSearch=new TextBox{Text=processQuery,MinWidth=72,Padding=new(8,6,30,6),
            ToolTip="Search an EXE or PID and its direct relatives.\nparent:firefox finds its children.  child:1234 finds its parent.\nUse exe: or pid: for direct hits only.  Esc clears."};
        System.Windows.Automation.AutomationProperties.SetName(search,"Search executable, PID, parent or child");
        var closedMatches=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var grid=new DataGrid{AutoGenerateColumns=false,HeadersVisibility=DataGridHeadersVisibility.Column,
            SelectionMode=DataGridSelectionMode.Single,SelectionUnit=DataGridSelectionUnit.FullRow,IsReadOnly=true,
            CanUserReorderColumns=true,CanUserResizeRows=false,CanUserAddRows=false,CanUserDeleteRows=false,
            EnableRowVirtualization=true,EnableColumnVirtualization=true,RowHeight=29,Background=Ui.Panel,
            BorderThickness=new(0),RowBackground=Ui.Panel,AlternatingRowBackground=Color("#1D232B"),
            GridLinesVisibility=DataGridGridLinesVisibility.None,FontSize=12.5};
        string sort="PrivateMiB";var direction=ListSortDirection.Descending;
        bool quiet=false,paused=false;
        var detail=T("Select a process to inspect it",12,Muted);
        var info=T("",12,Gold);
        var selected=(Row?)null;
        var trim=B("Trim RAM",()=>Act(true));
        var priority=B("Lower priority",()=>Act(false));
        var history=B("History",()=>{if(selected!=null)owner.ShowHistory(this,selected.Name);});
        var restart=B("Restart",()=>{if(selected!=null)owner.RestartApp(selected);});
        restart.Foreground=Green;
        ToolTipService.SetShowOnDisabled(restart,true);
        var force=B("Force close",()=>{if(selected!=null)Manage(selected,false);});
        var block=B("Block app",()=>{if(selected!=null)Manage(selected,true);});
        force.Foreground=Coral;block.Foreground=Gold;
        trim.ToolTip="Only for minimized apps quiet for 60+ seconds and using at least 64 MiB. May cause reloads.";
        priority.ToolTip="Switch a personal app between Normal and Below Normal until it exits.";
        void Update(Row? row)
        {
            selected=row;
            history.IsEnabled=row!=null;
            priority.IsEnabled=row!=null && Controls.Allowed(row) && row.Class is 32 or 16384;
            priority.Content=row?.Class==16384?"Set normal":"Lower priority";
            trim.IsEnabled=row?.Candidate==true && !paused;
            force.IsEnabled=block.IsEnabled=row!=null && Controls.Allowed(row) && owner.RestartingPid!=row.Id;
            restart.IsEnabled=owner.RestartingPid==null && row!=null && Restart.Eligible(row);
            restart.ToolTip=owner.RestartingPid!=null?"A restart is in progress.":
                restart.IsEnabled?"Request a normal close and reopen the executable after it exits. No force close.":
                "Select one of your app's windowed PIDs. Background helpers and process groups cannot be restarted.";
            if(row==null){detail.Text="Select a PID for controls   ·   Click an EXE group to expand";detail.ToolTip=null;return;}
            detail.Text=row.Group?$"{row.Name}.exe   /   {row.GroupSize} processes   /   Select an individual PID for controls":
                $"{row.Name}   /   PID {row.Id}   /   Parent   {row.Parent}   /   {row.ChildCount} children   /   {row.Activity}   /   {row.Priority}";
            detail.ToolTip=detail.Text;
        }
        void Act(bool isTrim)
        {
            var row=selected;if(row==null)return;
            string msg=isTrim?"Ask Windows to trim this app’s working set? This may slow its next use. It does not release committed memory.":
                $"Change this process to {(row.Class==32?"Below Normal":"Normal")} CPU priority until exit?";
            if(MessageBox.Show(owner,msg,$"{row.Name}   /   PID {row.Id}",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try
            {
                var current=owner.Latest!.Rows.SingleOrDefault(r=>r.Id==row.Id && r.Start==row.Start);
                if(current==null || current.Class!=row.Class || DateTimeOffset.Now-owner.Latest.Time>TimeSpan.FromSeconds(15))
                    throw new Exception("Sample changed or expired. Try again.");
                owner.Report(Controls.Apply(current,isTrim));
            }
            catch(Exception e){owner.Report(e.Message);}
        }
        void Col(string header,string field,int width,string? fmt=null)
        {
            var style=new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty,VerticalAlignment.Center));
            style.Setters.Add(new Setter(TextBlock.MarginProperty,new Thickness(8,0,8,0)));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
            if(field=="Label")
            {
                style.Setters.Add(new Setter(ToolTipProperty,new Binding("Value.Hint")));
                var groupStyle=new DataTrigger{Binding=new Binding("Value.Group"),Value=true};
                groupStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty,Gold));
                groupStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty,FontWeights.SemiBold));
                groupStyle.Setters.Add(new Setter(CursorProperty,Cursors.Hand));
                style.Triggers.Add(groupStyle);
            }
            if(fmt!=null) style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty,TextAlignment.Right));
            grid.Columns.Add(new DataGridTextColumn{Header=header,Width=width,SortMemberPath=field,ElementStyle=style,
                Binding=new Binding("Value."+field){Mode=BindingMode.OneWay,StringFormat=fmt,TargetNullValue="—"}});
        }
        Col("Executable","Label",191);Col("PID","Pid",64,"D");Col("CPU %","Cpu",70,"N2");Col("RAM MiB","RamMiB",87,"N0");
        Col("Parent  ·  PID","Parent",164);Col("Children","Children",80,"N0");
        Col("Private MiB","PrivateMiB",96,"N0");Col("GPU %","Gpu",72,"N1");Col("Local MiB","VramMiB",92,"N0");
        Col("↓ Mbps","DownMbps",88,"N3");Col("↑ Mbps","UpMbps",88,"N3");
        Col("Handles","Handles",86,"N0");Col("Threads","Threads",78,"N0");Col("Cores","Cores",69,"N2");
        Col("Δ Private","GrowthMiB",88,"+0.0;-0.0;0");Col("Δ Handles","HandleGrowth",91,"+#,0;-#,0;0");
        Col("Read MiB/s","ReadMiB",100,"N2");Col("Write MiB/s","WriteMiB",101,"N2");Col("Other ops/s","Other",106,"N0");
        Col("Dedicated MiB","DedicatedMiB",122,"N0");Col("Shared MiB","SharedMiB",105,"N0");Col("GPU commit MiB","GpuCommitMiB",128,"N0");
        Col("State","Activity",110);Col("Priority","Priority",110);Col("Started","Since",125);Col("Session","SessionNumber",82,"N0");
        grid.FrozenColumnCount=1;
        var controls=new DockPanel{Margin=new(0,0,0,9)};
        var pause=B("Freeze",()=>{});var idle=B("Quiet",()=>{});
        pause.Click+=(_,_)=>{paused=!paused;pause.Content=paused?"Resume":"Freeze";Select(pause,paused);Update(selected);Refresh();};
        idle.Click+=(_,_)=>{quiet=!quiet;Select(idle,quiet);Refresh();};
        idle.ToolTip=trim.ToolTip;
        var grouped=B("Group EXEs",()=>{},groupApps);
        grouped.ToolTip="Toggle executable groups and the flat PID list. Group totals reflect filtered members. GPU % shows the busiest PID.";
        grouped.Click+=(_,_)=>{groupApps=!groupApps;Select(grouped,groupApps);Refresh();};
        foreach(var b in new[]{grouped,idle,pause})b.Padding=new(8,7,8,7);
        DockTo(controls,Line(T("  "),grouped,idle,pause),Dock.Right);
        var field=new Grid();
        var cue=T("Search EXE, PID, parent or child",12,Muted);
        cue.Margin=new(11,0,5,0);cue.IsHitTestVisible=false;
        var clear=B("×",()=>{search.Clear();search.Focus();});
        clear.ToolTip="Clear search (Esc)";clear.HorizontalAlignment=HorizontalAlignment.Right;
        clear.Background=Brushes.Transparent;clear.FontSize=17;clear.Padding=new(6,0,6,0);
        field.Children.Add(search);field.Children.Add(cue);field.Children.Add(clear);
        controls.Children.Add(field);
        DockTo(root,controls,Dock.Top);
        var actions=new WrapPanel();
        foreach(var action in new[]{history,priority,trim,restart,force,block})
        {action.Margin=new(0,0,5,3);action.Padding=new(10,8,10,8);actions.Children.Add(action);}
        var footer=Stack(detail,actions,info);
        footer.Children[1].SetValue(MarginProperty,new Thickness(0,8,0,7));
        footer.Margin=new(0,10,0,0);
        DockTo(root,footer,Dock.Bottom);root.Children.Add(grid);
        body.Content=root;
        bool changing=false;
        var slots=new ObservableCollection<Slot>();
        grid.ItemsSource=slots;
        grid.SelectionChanged+=(_,_)=>{if(!changing)Update((grid.SelectedItem as Slot)?.Value);};
        grid.Sorting+=(_,e)=>{
            e.Handled=true;
            direction=sort==e.Column.SortMemberPath && direction==ListSortDirection.Descending?
                ListSortDirection.Ascending:ListSortDirection.Descending;
            sort=e.Column.SortMemberPath;Refresh();
        };
        void Toggle(Row r)
        {
            var list=search.Text.Trim().Length==0?expandedApps:closedMatches;
            if(!list.Add(r.Name))list.Remove(r.Name);
            Refresh();
        }
        grid.PreviewMouseLeftButtonDown+=(_,e)=>{
            if(e.OriginalSource is not DependencyObject o || ItemsControl.ContainerFromElement(grid,o) is not DataGridRow {Item:Slot slot})return;
            if(slot.Value.Group)
            {
                e.Handled=true;grid.Focus();grid.SelectedItem=slot;
                if(e.ClickCount==1)Toggle(slot.Value);
            }
            else if(e.ClickCount==2){e.Handled=true;owner.ShowHistory(this,slot.Value.Name);}
        };
        grid.PreviewKeyDown+=(_,e)=>{
            if(selected is not {Group:true} r)return;
            if(e.Key is Key.Enter or Key.Space || e.Key==Key.Left && r.Expanded || e.Key==Key.Right && !r.Expanded)
            {e.Handled=true;Toggle(r);}
        };
        void Prompt()
        {
            cue.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            clear.Visibility=search.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
        }
        Prompt();
        search.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){search.Clear();e.Handled=true;}};
        search.TextChanged+=(_,_)=>{
            Prompt();processQuery=search.Text;closedMatches.Clear();Refresh();
            if(slots.Count>0)grid.ScrollIntoView(slots[0]);
        };
        Frame? frozen=null;
        refresh=()=>{
            if(!paused || frozen==null)frozen=owner.Latest!;
            var q=search.Text.Trim();
            var filtered=ProcessList.Filter(frozen.Rows,q);
            if(quiet)filtered=filtered.Where(r=>r.Candidate).ToList();
            var rows=ProcessList.Display(filtered,sort,direction,groupApps,
                name=>q.Length==0?expandedApps.Contains(name):!closedMatches.Contains(name));
            var index=rows.FindIndex(x=>x.Id==selected?.Id && x.Start==selected.Start && x.Name==selected.Name);
            changing=true;
            while(slots.Count>rows.Count)slots.RemoveAt(slots.Count-1);
            for(int i=0;i<rows.Count;i++)
                if(i<slots.Count)slots[i].Set(rows[i]);else slots.Add(new(rows[i]));
            grid.SelectedIndex=index;
            foreach(var col in grid.Columns)col.SortDirection=col.SortMemberPath==sort?direction:null;
            changing=false;Update(index>=0?rows[index]:null);
            int flagged=filtered.Count(r=>r.Flag);
            info.Text=$"{filtered.Count} PIDs   ·   {filtered.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()} EXEs   ·   "+
                (quiet?"Minimized and quiet for 60 s or more":flagged>0?$"!   {flagged} GPU readings exceed card capacity":
                q.Length==0?"Ctrl+F to search   ·   Try parent:firefox or child:1234":"Esc to clear   ·   Double-click a PID for history");
        };
        Update(null);
    }

    void Sensors(bool isGpu)
    {
        var stack=Stack();var heading=T("",17,Ui.Text,true);heading.Margin=new(0,2,0,8);stack.Children.Add(heading);
        var tiles=new UniformGrid{Columns=2};stack.Children.Add(tiles);
        var updates=new List<Action<Frame>>();
        void Add(string title,Brush color,Func<Frame,double?> read,Func<Frame,string> main,Func<Frame,string> note,double floor=0)
        {
            var tile=new Tile(title,color,floor);
            tiles.Children.Add(tile);updates.Add(f=>tile.Update(main(f),note(f),owner.Frames.Select(read)));
        }
        if(isGpu)
        {
            Add("VRAM IN USE",Gold,f=>f.Gpu.Used,f=>Gi(f.Gpu.Used),f=>Gi(f.Gpu.Free)+" free  /  "+Gi(f.Gpu.Capacity));
            Add("GPU BUSY",Green,f=>f.Gpu.Busy,f=>Pct(f.Gpu.Busy),f=>"Memory busy   "+Pct(f.Gpu.MemoryBusy),100);
            Add("3D",Blue,f=>f.Gpu.ThreeD,f=>Pct(f.Gpu.ThreeD),f=>"Compute   "+Pct(f.Gpu.Compute),100);
            Add("COPY",Green,f=>f.Gpu.Copy,f=>Pct(f.Gpu.Copy),f=>"Shared   "+Gi(f.Gpu.Shared),100);
            Add("VIDEO ENCODE",Gold,f=>f.Gpu.Encode,f=>Pct(f.Gpu.Encode),f=>"Busiest video encoder",100);
            Add("VIDEO DECODE",Blue,f=>f.Gpu.Decode,f=>Pct(f.Gpu.Decode),f=>"Busiest video decoder",100);
            Add("BOARD POWER",Coral,f=>f.Gpu.Power,f=>N(f.Gpu.Power,"N1"," W"),f=>N(f.Gpu.Temp,"N0"," °C")+"   /   Fan  "+Pct(f.Gpu.Fan));
            Add("GRAPHICS CLOCK",Green,f=>f.Gpu.Clock,f=>N(f.Gpu.Clock,"N0"," MHz"),f=>"Memory   "+N(f.Gpu.MemoryClock,"N0"," MHz"));
        }
        else
        {
            Add("AVAILABLE RAM",Green,f=>f.Available,f=>Gi(f.Available),f=>Gi(f.Total)+" usable");
            Add("STANDBY CACHE",Blue,f=>f.Standby,f=>Gi(f.Standby),f=>"Included in available RAM");
            Add("SYSTEM COMMIT",Gold,f=>f.Commit,f=>Gi(f.Commit),f=>"Limit   "+Gi(f.Limit));
            Add("PAGEFILE USED",Green,f=>f.FileUsed,f=>Gi(f.FileUsed),f=>Gi(f.FileSize)+" allocated");
            Add("PAGES IN",Blue,f=>f.PagesIn,f=>N(f.PagesIn,"N0"," / s"),f=>"Includes memory-mapped files");
            Add("PAGES OUT",Gold,f=>f.PagesOut,f=>N(f.PagesOut,"N0"," / s"),f=>"Writes to free physical pages");
            Add("KERNEL NONPAGED",Coral,f=>f.Nonpaged,f=>Gi(f.Nonpaged),f=>"Paged pool   "+Gi(f.Paged));
            Add("DISK LATENCY",Blue,f=>f.DiskMs,f=>N(f.DiskMs,"N2"," ms"),f=>"All disks   /   DPC   "+Pct(f.Dpc));
        }
        var text=T("",13,Muted);text.TextWrapping=TextWrapping.Wrap;text.Margin=new(4,5,8,5);stack.Children.Add(text);
        body.Content=Scroll(stack);
        refresh=()=>{
            var f=owner.Latest!;heading.Text=isGpu?f.Gpu.Name:"Physical & virtual memory";
            foreach(var update in updates)update(f);
            text.Text=isGpu?"Engine load uses the busiest engine of each type. A dash means the driver did not report a value. Per-process GPU accounting can exceed physical usage.":
                $"Peak commit since boot   {Gi(f.Peak)}\n{f.Policy}\n"+(f.Files==null?"Pagefile counters unavailable":
                string.Join("\n",f.Files.Select(p=>$"{p.Path}    {Gi(p.Used)} used   /   {Gi(p.Peak)} peak")));
        };
    }

    void AiPanel()
    {
        var stack=Stack();body.Content=Scroll(stack);
        refresh=()=>{
            stack.Children.Clear();
            var f=owner.Latest!;
            var header=T("Local inference",19,Ui.Text,true);header.Margin=new(0,0,0,10);stack.Children.Add(header);
            var sub=T($"{f.Gpu.Name}    /    {Gi(f.Gpu.Free)} VRAM free",13,Gold);sub.Margin=new(0,0,0,14);stack.Children.Add(sub);
            if(owner.Engines.Count==0)stack.Children.Add(T("Checking local services…",14,Muted));
            foreach(var e in owner.Engines)
            {
                var line=new DockPanel();
                DockTo(line,T(e.State,13,e.State=="Offline"?Muted:Green,true),Dock.Right);
                line.Children.Add(T(e.Provider,15,Gold,true));
                var model=T(e.Model,18,Ui.Text,true);model.TextWrapping=TextWrapping.Wrap;model.Margin=new(0,8,0,6);
                var detail=T(e.Detail,12,Muted);detail.TextWrapping=TextWrapping.Wrap;
                var box=Box(Stack(line,model,T(e.Rate,19,Green,true),detail),16);box.Margin=new(0,0,7,10);
                stack.Children.Add(box);
            }
            var hint=T("Only local services are queried. Live STRATA decode, last LM Studio server decode, and sampled Forge steps use different timing sources.",12,Muted);
            hint.TextWrapping=TextWrapping.Wrap;stack.Children.Add(hint);
        };
    }
}
