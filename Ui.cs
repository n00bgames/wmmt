using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace WMMT;

internal static class Ui
{
    public static Brush Color(string s){var b=(SolidColorBrush)new BrushConverter().ConvertFrom(s)!;b.Freeze();return b;}
    public static readonly Brush Bg=Color("#101215"), Panel=Color("#191E25"), Text=Color("#F5F7FA"),
        Muted=Color("#AAB4C2"), Gold=Color("#E8B84D"), Edge=Color("#3B4654"),Raised=Color("#282F39"),
        Green=Color("#6ED6B0"),Blue=Color("#7DB7F6"),Coral=Color("#EA967B");
    public static TextBlock T(string s="",double size=13,Brush? color=null,bool bold=false)=>new(){
        Text=s,FontSize=size,Foreground=color??Text,VerticalAlignment=VerticalAlignment.Center,
        FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextTrimming=TextTrimming.CharacterEllipsis};
    public static Button B(string label,Action action,bool selected=false)
    {
        var b=new Button{Content=label}; Select(b,selected);b.Click+=(_,_)=>action();return b;
    }
    public static void Select(Button b,bool selected)
    {b.Background=selected?Gold:Raised;b.Foreground=selected?Bg:Text;}
    public static Border Box(UIElement child,int padding=12,Brush? color=null)=>new(){
        Child=child,Padding=new(padding),Background=color??Panel,CornerRadius=new(6)};
    public static StackPanel Stack(params UIElement[] children)
    {
        var p=new StackPanel();
        foreach(var e in children)p.Children.Add(e);
        return p;
    }
    public static StackPanel Line(params UIElement[] children)
    {var p=Stack(children);p.Orientation=Orientation.Horizontal;return p;}
    public static void DockTo(DockPanel parent,UIElement e,Dock dock)
    {DockPanel.SetDock(e,dock);parent.Children.Add(e);}
    public static string N(double? value,string fmt="N1",string suffix="")=>value==null?"—":value.Value.ToString(fmt)+suffix;
    public static string Gi(double? bytes)=>N(bytes/1073741824,"N2"," GiB");
    public static string Pct(double? v)=>N(v,"N1","%");
    public static ScrollViewer Scroll(UIElement child)=>new(){Content=child,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
}

internal sealed class Plot : FrameworkElement
{
    readonly Brush brush;
    readonly double floor;
    double?[] data=[];
    readonly bool details;
    public Plot(Brush color,double minimum=0,bool large=false)
    {brush=color;floor=minimum;details=large;Height=large?74:34;ClipToBounds=true;}
    public void Set(IEnumerable<double?> values){data=values.ToArray();InvalidateVisual();}
    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight;
        double max=Math.Max(Math.Max(floor,1),data.Max()??0);
        var grid=new Pen(Ui.Edge,.6);
        dc.DrawLine(grid,new(0,h-1),new(w,h-1));
        if(details)for(int i=1;i<=3;i++) dc.DrawLine(grid,new(0,h*i/4),new(w,h*i/4));
        var pen=new Pen(brush,1.6);
        System.Windows.Point? last=null;
        for(int i=0;i<data.Length;i++)
        {
            if(data[i] is not double d){last=null;continue;}
            var pt=new System.Windows.Point(data.Length==1?w-4:2+(w-5)*i/(data.Length-1),h-3-(h-6)*d/max);
            if(last is {} prev)dc.DrawLine(pen,prev,pt);
            if(i==data.Length-1 || last==null)dc.DrawEllipse(brush,null,pt,2.5,2.5);
            last=pt;
        }
    }
}
internal class Tile : Border
{
    readonly TextBlock value=Ui.T("",21,Ui.Text,true), note=Ui.T("",12,Ui.Muted);
    readonly Plot chart;
    public Tile(string title,Brush color,double scale=0,bool small=false)
    {
        chart=new Plot(color,scale);
        var text=Ui.Stack(Ui.T(title,11,color,true),value,note);
        var body=new DockPanel();
        if(small){chart.Width=64;Ui.DockTo(body,chart,Dock.Right);}
        else Ui.DockTo(body,chart,Dock.Bottom);
        body.Children.Add(text);
        Child=body;Padding=new(13,10,13,9);Background=Ui.Panel;CornerRadius=new(6);Margin=new(0,0,7,7);
    }
    public void Update(string main,string detail,IEnumerable<double?> points)
    {
        value.Text=main;note.Text=detail;ToolTip=main+"  ·  "+detail;chart.Set(points);
    }
}
