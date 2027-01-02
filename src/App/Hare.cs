using System;
using System.Linq;

// The hare from the Stream Deck keys (bin/hop.js), drawn by the app. Same grid, poses and rhythm.
static class Hare {
 static readonly string[] Head={"aaaaaaaaaabbb","aaaaaaaaaabbbb","aaaaaaaaaaabbbb","aaaaabbbbaaabbbb","aaaaaabbbbbbbbbbbbb","aaaaaaaddbbbbbbbbbbb","aaaaaaaaaaabbbbbbccbb","aaaaaabbbbbbbbbbbccbbc","aaaaabbbbbbbbbbbbbbbbb","aabbabbbbbbbbbbbbbbbb","aabbbbbbbbbbbbbbdddd","aaadbbbbbbbbbbbbbbb"};
 static string[] Legs(params string[] rows){return Head.Concat(rows).ToArray();}
 static readonly string[] Stretch=Legs("aaaaabbbbbdddddabbbb","aaaabbbbddaaaaaaaabbb","aaabbbbaaaaaaaaaaaadd","aabbb","aadd");
 static readonly string[] Gather=Legs("aaaaabbbbbbbddbbbb","aaaaaabbbbbbdabbb","aaaaaaaabbbbbbbd","aaaaaaaaaabbbddd","");
 static readonly string[] Land=Legs("aaaabbbbbddddddbbbb","aabbbbbddaaaaaabbb","aabbbaaaaaaaaaaabb","aaddaaaaaaaaaaaabb","aaaaaaaaaaaaaaaadd");
 static readonly string[] Push=Legs("aaaaabbbbbddddddbbbb","aaaaabbbbdaaaaaaabbdd","aaaaabbbd","aaaaaabbb","aaaaaadd");
 static readonly string[][] Run={Gather,Push,Stretch,Land},Hop={Push,Stretch,Stretch,Stretch,Land,Land};
 const int RunBeats=14;
 public const int Beats=RunBeats+18,HopBeats=6;
 static readonly int[] Levels={0,5,9,0};
 static Brush Paint(string hex){var b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);b.Freeze();return b;}
 public static readonly Brush Relay=Paint("#FF6A33"),Exit=Desktop.B("#CFC9C0");
 static readonly Brush Fur=Desktop.B("#FFF4DA"),Dark=Paint("#171310"),Shade=Paint("#FFB071"),Ground=Desktop.B("#45413D");

 public static void Draw(DrawingContext dc,string[] grid,double x,double y,double cell,Brush fur=null){
  for(int r=0;r<grid.Length;r++){
   string row=grid[r];
   for(int c=0;c<row.Length;){
    int end=c+1;while(end<row.Length && row[end]==row[c])end++;
    if(row[c]!='a')dc.DrawRectangle(row[c]=='b'?fur??Fur:row[c]=='d'?Shade:c>19?Relay:Dark,null,new Rect(x+c*cell,y+r*cell,(end-c)*cell,cell));
    c=end;
   }
  }
 }
 static double Arc(double t){return 4*t*(1-t);}
 public static void Standing(DrawingContext dc,double x,double ground,double cell,Brush fur=null){Draw(dc,Stretch,x-12*cell,ground-17*cell,cell,fur);}
 // Hopping, with its feet at x, ground. "step" 0 to HopBeats-1 is one hop.
 public static void Hopping(DrawingContext dc,int step,double x,double ground,double cell,Brush fur=null){Draw(dc,Hop[step%HopBeats],x-12*cell,ground-17*cell,cell,fur);}
 // The key's scene on a wider stage: a run, then a hop onto the relay, onto the exit and back down.
 public static void Scene(DrawingContext dc,int beat,double width,double ground,double cell,double feet){
  int b=((beat%Beats)+Beats)%Beats;double step=2*cell,loop=Beats*step;
  Action<double,double,Action<double>> at=(x,w,draw)=>{
   double left=(((x-b*step)%loop)+loop)%loop-loop;
   for(;left<width;left+=loop)if(left+w>0)draw(left);
  };
  for(double x=0;x<loop;x+=loop/6)at(x,6*cell,p=>dc.DrawRectangle(Ground,null,new Rect(p,ground,6*cell,cell)));
  for(int n=1;n<3;n++){
   double h=Levels[n]*cell/3;var paint=n==1?Relay:Exit;
   at(feet+(RunBeats+n*HopBeats)*step-5*cell,10*cell,p=>{dc.DrawRectangle(paint,null,new Rect(p,ground-h,10*cell,h+cell));dc.DrawRectangle(Dark,null,new Rect(p+cell,ground-h+cell,cell,cell));});
  }
  string[] pose;double lift;
  if(b<RunBeats){pose=Run[b%4];lift=b%4==2?cell:0;}
  else{int hop=(b-RunBeats)/HopBeats,i=(b-RunBeats)%HopBeats;double t=i/(double)HopBeats;pose=Hop[i];lift=(Levels[hop]+(Levels[hop+1]-Levels[hop])*t+6*Arc(t))*cell/3;}
  Draw(dc,pose,feet-12*cell,ground-17*cell-lift,cell);
 }
}

// The strip beside the state on Overview when the map is turned off. Empty, and costs nothing, unless Hopscura is working.
sealed class HareRun : Drawn {
 int beat=-1;
 public int Beat {get{return beat;}set{if(value==beat)return;beat=value;InvalidateVisual();}}
 protected override void OnRender(DrawingContext dc){
  if(beat<0 || ActualWidth<120 || ActualHeight<48)return;
  dc.PushClip(new RectangleGeometry(new Rect(0,0,ActualWidth,ActualHeight)));
  Hare.Scene(dc,beat,ActualWidth,Math.Floor(ActualHeight)-6,2,Math.Floor(ActualWidth*.36));
  dc.Pop();
 }
}

// The usual sign for on and off: a ring that is open at the top, and a line.
sealed class PowerSign : Drawn {
 Brush ink;
 public void Show(Brush color){if(ReferenceEquals(color,ink))return;ink=color;InvalidateVisual();}
 protected override void OnRender(DrawingContext dc){
  double size=Math.Min(ActualWidth,ActualHeight);if(size<8 || ink==null)return;
  var pen=new Pen(ink,size*.105){LineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};Point mid=new Point(ActualWidth/2,ActualHeight*.54);double r=size*.38;
  var ring=new StreamGeometry();
  using(var g=ring.Open())for(int i=0;i<=40;i++){double turn=(-50+i*7.0)*Math.PI/180;var at=new Point(mid.X+r*Math.Cos(turn),mid.Y+r*Math.Sin(turn));if(i==0)g.BeginFigure(at,false,false);else g.LineTo(at,true,true);}
  var line=new StreamGeometry();
  using(var g=line.Open()){g.BeginFigure(new Point(mid.X,ActualHeight*.07),false,false);g.LineTo(new Point(mid.X,mid.Y-size*.06),true,true);}
  dc.DrawGeometry(null,pen,ring);dc.DrawGeometry(null,pen,line);
 }
}
