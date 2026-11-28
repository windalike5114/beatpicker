using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Beatpicker {
internal sealed class MapData {
    public readonly Dictionary<string,Point> Points=new Dictionary<string,Point>();
    public readonly Dictionary<string,Rect> Bounds=new Dictionary<string,Rect>();
}
internal static class Layout {
    // Odd-row, pointy-top hexagons. Center spacing uses a unit circumradius.
    static Point Center(int x,int y){return new Point(Math.Sqrt(3)*(x+(y&1)*.5),1.5*y);}
    static long Key(int x,int y){return ((long)x<<32)|(uint)y;}
    static double Norm(double v,double a,double b){return b-a<1e-6?.5:Math.Min(1,Math.Max(0,(v-a)/(b-a)));}
    static double Tone(Features a,Features b){
        double sum=0;
        for(int i=0;i<a.Tone.Length;i++){double d=a.Tone[i]-b.Tone[i];sum+=d*d*(i<6?1.1:i==6?1.4:.65);}
        return Math.Min(2.5,Math.Sqrt(sum));
    }
    public static MapData Build(IEnumerable<Sample> items){
        var data=new MapData();
        foreach(var group in items.Where(s=>s.F!=null&&s.State=="Ready").GroupBy(s=>s.Kind)){
            var list=group.ToList();double width=Math.Max(3,Math.Sqrt(list.Count)*1.14),height=Math.Max(3,width*.79);
            double x0=list.Min(s=>s.F.Bright),x1=list.Max(s=>s.F.Bright),y0=list.Min(s=>s.F.Tail),y1=list.Max(s=>s.F.Tail);
            var used=new Dictionary<long,Sample>();var fullRings=new Dictionary<long,int>();
            var targets=list.Select(s=>new {s,x=Norm(s.F.Bright,x0,x1)*width,y=(1-Norm(Math.Log(1+s.F.Tail*100),Math.Log(1+y0*100),Math.Log(1+y1*100)))*height})
                .OrderBy(t=>Math.Floor(t.y/2)).ThenBy(t=>Math.Floor(t.x/2)).ThenBy(t=>t.s.F.Tone[0]).ThenBy(t=>t.s.F.Tone[3]).ThenBy(t=>t.s.Id,StringComparer.Ordinal);
            Rect bounds=Rect.Empty;
            foreach(var t in targets){
                int cy=(int)Math.Round(t.y),cx=(int)Math.Round(t.x-(cy&1)*.5),bx=cx,by=cy;
                double best=double.MaxValue;
                long targetKey=Key(cx,cy);int startRadius;fullRings.TryGetValue(targetKey,out startRadius);
                for(int radius=startRadius;;radius++){
                    bool free=false;
                    for(int dy=-radius;dy<=radius;dy++)for(int dx=-radius;dx<=radius;dx+=(Math.Abs(dy)==radius?1:2*radius)){

                        int x=cx+dx,y=cy+dy;if(used.ContainsKey(Key(x,y)))continue;free=true;
                        double px=x+(y&1)*.5-t.x,py=y-t.y;
                        double score=px*px+py*py*.84;
                        if(score-1.2>best)continue;
                        double near=double.MaxValue;
                        for(int ny=y-1;ny<=y+1;ny++)for(int nx=x-1;nx<=x+1;nx++){
                            if((Center(nx,ny)-Center(x,y)).LengthSquared>3.01)continue;
                            Sample neighbor;if(used.TryGetValue(Key(nx,ny),out neighbor))near=Math.Min(near,Tone(t.s.F,neighbor.F));
                        }
                        if(near<double.MaxValue)score+=2.15*near-1.15;
                        if(score<best){best=score;bx=x;by=y;}
                    }
                    if(!free&&radius==startRadius){startRadius++;fullRings[targetKey]=startRadius;}
                    if(best<double.MaxValue && (radius-.5)*(radius-.5)*.8>best+2 && radius>=2)break;
                }
                used[Key(bx,by)]=t.s;var p=Center(bx,by);data.Points[t.s.Id]=p;bounds.Union(new Rect(p.X-1,p.Y-1,2,2));
            }
            data.Bounds[group.Key]=bounds;
        }
        return data;
    }
}
}

