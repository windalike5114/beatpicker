using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Beatpicker {
internal static class Ink {
    static readonly Dictionary<string,SolidColorBrush> brushes=new Dictionary<string,SolidColorBrush>();
    public static Brush B(string hex){SolidColorBrush b;if(!brushes.TryGetValue(hex,out b)){b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);b.Freeze();brushes[hex]=b;}return b;}
    public static Pen P(string hex,double width){return new Pen(B(hex),width);}
    public static void Text(DrawingContext dc,string s,double x,double y,double size,string color,double width=500,bool bold=false){
        if(width<2)return;var f=new FormattedText(s,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal),size,B(color),Application.Current!=null&&Application.Current.MainWindow!=null?VisualTreeHelper.GetDpi(Application.Current.MainWindow).PixelsPerDip:1.0);
        f.MaxTextWidth=width;f.MaxLineCount=1;f.Trimming=TextTrimming.CharacterEllipsis;dc.DrawText(f,new Point(x,y));
    }
    static readonly Brush gradient=Gradient();
    static Brush Gradient(){var g=new LinearGradientBrush();g.StartPoint=new Point(0,0.7);g.EndPoint=new Point(.92,.3);g.GradientStops.Add(new GradientStop(Color.FromRgb(255,184,88),0));g.GradientStops.Add(new GradientStop(Color.FromRgb(245,109,44),.38));g.GradientStops.Add(new GradientStop(Color.FromRgb(214,79,40),1));g.Freeze();return g;}
    public static void Wave(DrawingContext dc,Rect r,Features f,double scale,bool selected){
        double mid=r.Y+r.Height/2;dc.DrawLine(P("#3B3631",.7),new Point(r.Left,mid),new Point(r.Right,mid));
        if(f==null || f.Peaks==null || r.Width<=1)return;
        double width=r.Width*Math.Min(1,f.Duration/Math.Max(.001,scale));int steps=Math.Max(1,Math.Min(f.Peaks.Length,(int)Math.Ceiling(width)));
        var g=new StreamGeometry();using(var ctx=g.Open()){
            ctx.BeginFigure(new Point(r.Left,mid),true,true);var lower=new List<Point>();
            for(int i=0;i<steps;i++){int a=i*f.Peaks.Length/steps,b=(i+1)*f.Peaks.Length/steps;int p=0;for(int j=a;j<b;j++)p=Math.Max(p,f.Peaks[j]);double amp=r.Height*.48*p/255.0;
                double x=r.X+width*(i+.5)/steps;ctx.LineTo(new Point(x,mid-amp),true,false);lower.Add(new Point(x,mid+amp));}
            ctx.LineTo(new Point(r.X+width,mid),true,false);lower.Reverse();ctx.PolyLineTo(lower,true,false);
        }g.Freeze();dc.DrawGeometry(selected?B("#FFE3BF"):gradient,null,g);
    }
}
internal sealed class Strip:FrameworkElement {
    public Features F;public double Progress=-1;
    protected override void OnRender(DrawingContext dc){var r=new Rect(0,0,ActualWidth,ActualHeight);Ink.Wave(dc,r,F,F==null?1:F.Duration,false);
        if(Progress>=0){double x=r.Width*Math.Min(1,Progress);dc.DrawLine(Ink.P("#FFF0D8",1.5),new Point(x,0),new Point(x,r.Height));}}
}
internal sealed class Surface:FrameworkElement {
    public List<Sample> Visible=new List<Sample>();public MapData Map=new MapData();public Session Session;
    public HashSet<string> Batch=new HashSet<string>();public string Kind="All";public bool Hex=true;
    public double Zoom=1,Scroll,WallSeconds=1;Vector pan=new Vector();public double MaxScroll,ViewHeight;
    public Action<Sample,bool> Click;public Action<Sample> Menu;public Action Changed;
    Dictionary<string,Vector> offsets=new Dictionary<string,Vector>();Rect allBounds;
    readonly List<KeyValuePair<Sample,Rect>> hits=new List<KeyValuePair<Sample,Rect>>();
    Point down,last;Sample pressed;bool moved,held;double radius;Point origin;
    static StreamGeometry Hexagon(double x,double y,double r){
        var g=new StreamGeometry();using(var c=g.Open()){
            for(int i=0;i<6;i++){double a=(i*60-90)*Math.PI/180;var p=new Point(x+r*Math.Cos(a),y+r*Math.Sin(a));if(i==0)c.BeginFigure(p,true,true);else c.LineTo(p,true,false);}
        }g.Freeze();return g;
    }
    public void Reset(){Zoom=1;pan=new Vector();Scroll=0;InvalidateVisual();}
    public void Magnify(double factor,Point? around){
        if(!Hex){Zoom=Math.Max(.65,Math.Min(2.4,Zoom*factor));Scroll=0;InvalidateVisual();return;}
        double next=Math.Max(.3,Math.Min(10,Zoom*factor)),ratio=next/Zoom;
        Point anchor=around??new Point(ActualWidth/2,ActualHeight/2);Vector delta=anchor-new Point(ActualWidth/2,ActualHeight/2);
        pan=delta+(pan-delta)*ratio;Zoom=next;InvalidateVisual();
    }
    public void PrepareMap(){
        offsets.Clear();allBounds=Rect.Empty;
        if(Kind!="All"){Rect r;if(Map.Bounds.TryGetValue(Kind,out r)){offsets[Kind]=new Vector();allBounds=r;}return;}
        var groups=Map.Bounds.OrderBy(p=>p.Key,StringComparer.Ordinal).ToList();if(groups.Count==0)return;
        int cols=(int)Math.Ceiling(Math.Sqrt(groups.Count));
        double width=groups.Max(p=>p.Value.Width)+4,height=groups.Max(p=>p.Value.Height)+5;
        for(int i=0;i<groups.Count;i++){var kv=groups[i];var d=new Vector((i%cols)*width-kv.Value.Left,(i/cols)*height-kv.Value.Top);offsets[kv.Key]=d;var r=kv.Value;r.Offset(d);r.Inflate(0,1.3);allBounds.Union(r);}
    }
    protected override void OnRender(DrawingContext dc){
        double w=ActualWidth,h=ActualHeight;if(w<2||h<2)return;
        dc.DrawRectangle(Ink.B("#111213"),null,new Rect(0,0,w,h));hits.Clear();ViewHeight=h;
        if(Hex)DrawMap(dc,w,h);else DrawWall(dc,w,h);
        if(Changed!=null)Changed();
    }
    void DrawMap(DrawingContext dc,double w,double h){
        MaxScroll=0;
        for(double y=16;y<h;y+=26)for(double x=15;x<w;x+=26)dc.DrawEllipse(Ink.B("#292929"),null,new Point(x,y),.8,.8);
        if(allBounds.IsEmpty)return;
        radius=Math.Max(.15,Math.Min(22,Math.Min((w-68)/Math.Max(2,allBounds.Width),(h-64)/Math.Max(2,allBounds.Height))))*Zoom;
        origin=new Point(w/2-(allBounds.X+allBounds.Width/2)*radius+pan.X,h/2-(allBounds.Y+allBounds.Height/2)*radius+pan.Y);
        if(Kind=="All")foreach(var kv in offsets){Rect r=Map.Bounds[kv.Key];var t=Screen(r.TopLeft+kv.Value);Ink.Text(dc,kv.Key,t.X,t.Y-14,10,"#AAA197",125);}
        foreach(var s in Visible){
            Point p;Vector ofs;if(!Map.Points.TryGetValue(s.Id,out p)||!offsets.TryGetValue(s.Kind,out ofs))continue;
            var a=Screen(p+ofs);if(a.X+radius<0||a.X-radius>w||a.Y+radius<0||a.Y-radius>h)continue;
            bool select=Batch.Contains(s.Id)||Session.Selected==s.Id,playing=Session.Playing==s.Id;int slot=Session.Slot(s.Id),rec=Session.History.IndexOf(s.Id);
            string fill=playing?"#FFF1D6":select?"#FFD7A4":rec==0?"#FFBA72":rec>0?"#E99053":slot>=0?"#E5A36B":ColorsFor(s);
            var shape=Hexagon(a.X,a.Y,Math.Max(.3,radius*.93));dc.DrawGeometry(Ink.B(fill),select?Ink.P("#FFE5C3",1.7):null,shape);
            string mark=(playing?"▶":"")+(slot>=0?(slot+1).ToString():"");if(mark.Length>0 && radius>=5)Ink.Text(dc,mark,a.X-radius*.56,a.Y-radius*.58,Math.Max(7,Math.Min(15,radius*.9)),"#291B11",radius*1.65,true);
            hits.Add(new KeyValuePair<Sample,Rect>(s,new Rect(a.X-radius*.866,a.Y-radius,radius*1.732,radius*2)));
        }
        Ink.Text(dc,"↑  LONG TAIL",10,8,10,"#B1ACA5");Ink.Text(dc,"BRIGHT  →",Math.Max(0,w-74),h-20,10,"#B1ACA5");
    }
    static readonly string[] palette={"#B64B2A","#BF512B","#C95B2F","#D36A32","#DD7534","#E7833B","#EB9144","#EE9E4B"};
    static string ColorsFor(Sample s){return palette[Math.Max(0,Math.Min(palette.Length-1,(int)Math.Round((s.F.Bright-5)*1.6)))];}
    Point Screen(Point p){return new Point(origin.X+p.X*radius,origin.Y+p.Y*radius);}
    void DrawWall(DrawingContext dc,double w,double h){
        double pad=10,gap=6,target=116*Zoom;int cols=Math.Max(1,(int)((w-2*pad+gap)/(target+gap)));
        double cw=(w-2*pad-gap*(cols-1))/cols,ch=65*Zoom;int rows=(Visible.Count+cols-1)/cols;
        MaxScroll=Math.Max(0,2*pad+rows*(ch+gap)-gap-h);Scroll=Math.Max(0,Math.Min(MaxScroll,Scroll));int first=Math.Max(0,(int)((Scroll-pad)/(ch+gap)))*cols;
        for(int i=first;i<Visible.Count;i++){
            double x=pad+(i%cols)*(cw+gap),y=pad+(i/cols)*(ch+gap)-Scroll;if(y>h)break;
            var r=new Rect(x,y,cw,ch);var s=Visible[i];bool sel=Batch.Contains(s.Id)||s.Id==Session.Selected;bool playing=s.Id==Session.Playing;
            dc.DrawRoundedRectangle(Ink.B(sel?"#30261E":"#1E1F20"),Ink.P(sel?"#EFA56F":"#30302E",sel?1.4:1),r,4,4);
            if(s.F!=null)Ink.Wave(dc,new Rect(x+8,y+5,cw-16,ch-26),s.F,WallSeconds,sel);
            else Ink.Text(dc,s.State,x+8,y+6,11,"#CEAC90",cw-16);
            int slot=Session.Slot(s.Id);string badge=(playing?"▶ ":"")+(slot>=0?"#"+(slot+1):"");
            if(badge.Length>0){dc.DrawRoundedRectangle(Ink.B("#3A2A20"),null,new Rect(x+3,y+2,Math.Min(cw-6,8+badge.Length*9),16),2,2);Ink.Text(dc,badge,x+6,y+1,11,"#FFD2A5");}
            string name=(s.State=="File missing"?"Missing · ":"")+(s.Star?"★ ":"")+s.Name;Ink.Text(dc,name,x+7,y+ch-20,11,sel?"#FFF1E3":"#CCC7BE",cw-14);
            hits.Add(new KeyValuePair<Sample,Rect>(s,r));
        }
    }
    Sample At(Point p){
        foreach(var kv in hits){var r=kv.Value;if(!r.Contains(p))continue;
            if(Hex && Math.Abs(p.Y-r.Y-r.Height/2)/(r.Height/2)+Math.Abs(p.X-r.X-r.Width/2)/r.Width>1)continue;
            return kv.Key;}return null;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){Focus();down=last=e.GetPosition(this);pressed=At(down);held=true;moved=false;CaptureMouse();e.Handled=true;}
    protected override void OnMouseMove(MouseEventArgs e){
        var p=e.GetPosition(this);if(!held){var s=At(p);string tip=s==null?null:s.Name+"  ·  "+s.Kind+"  ·  "+s.State;if(!object.Equals(ToolTip,tip))ToolTip=tip;Cursor=s==null?Cursors.Arrow:Cursors.Hand;return;}
        if(e.LeftButton!=MouseButtonState.Pressed){held=false;ReleaseMouseCapture();return;}
        if(!moved&&(p-down).Length<5)return;moved=true;
        if(pressed!=null){var id=pressed.Id;held=false;ReleaseMouseCapture();DragDrop.DoDragDrop(this,new DataObject("Beatpicker.Sample",id),DragDropEffects.Copy);}
        else if(Hex){pan+=p-last;InvalidateVisual();}last=p;
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){bool click=held&&!moved;held=false;ReleaseMouseCapture();if(click&&pressed!=null&&Click!=null)Click(pressed,(Keyboard.Modifiers&ModifierKeys.Control)!=0);e.Handled=true;}
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e){var s=At(e.GetPosition(this));if(s!=null&&Menu!=null)Menu(s);}
    protected override void OnMouseWheel(MouseWheelEventArgs e){if(Hex || (Keyboard.Modifiers&ModifierKeys.Control)!=0)Magnify(e.Delta>0?1.14:1/1.14,e.GetPosition(this));else{Scroll=Math.Max(0,Math.Min(MaxScroll,Scroll-e.Delta*.65));InvalidateVisual();}e.Handled=true;}
}
}

