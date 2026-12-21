using System;
using System.Windows;
using System.Windows.Media;

// A fixed pixel grid keeps the skyline crisp as the window changes size.
sealed class Skyline : FrameworkElement {
 static SolidColorBrush Paint(string hex) {
  var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);
  brush.Freeze(); return brush;
 }
 static readonly Brush Ink=Paint("#191719"), Near=Paint("#332023"), Far=Paint("#753528"), Glow=Paint("#FF702D"), Gold=Paint("#FFD49D");
 static readonly Brush[] Lights={Paint("#9A4431"),Paint("#FF9062"),Paint("#F95F27"),Paint("#FFC38B")};
 static readonly Brush[] Sky={Paint("#311E20"),Paint("#532622"),Paint("#833325"),Paint("#BD4527"),Paint("#F35B25")};
 static void Fill(DrawingContext dc,Brush b,int x,int y,int w,int h) {
  dc.DrawRectangle(b,null,new Rect(x,y,w,h));
 }
 static void Tower(DrawingContext dc,int x,int tip,int height){
  int middle=tip+height/2;
  for(int j=0;j<height;j++){
   int half=(int)(6.0*j*j/(height*height));
   Fill(dc,Ink,x-half,tip+j,1,1);
   Fill(dc,Ink,x+half,tip+j,1,1);
   if(j%7==0) Fill(dc,Ink,x-half-1,tip+j,half*2+3,1);
  }
  Fill(dc,Ink,x-4,middle,9,2);
  Fill(dc,Ink,x-2,tip+6,5,2);
  Fill(dc,Ink,x,tip-6,1,7); Fill(dc,Gold,x,tip-7,1,1);
 }
 static void Buildings(DrawingContext dc,Random rand,Brush wall,int baseline,int min,int max,int start){
  for(int x=start;x<240;){
   int width=rand.Next(5,14),h=rand.Next(min,max),y=baseline-h;
   Fill(dc,wall,x,y,width,h+4);
   if(rand.Next(3)==0)Fill(dc,wall,x+2,y-2,3,2);
   if(rand.Next(4)==0)Fill(dc,wall,x+width-2,y-4,1,4);
   if(wall!=Far){
    for(int col=1;col<width-1;col+=3)
     for(int row=y+2;row<baseline-1;row+=3)
      if(rand.Next(6)<2)Fill(dc,Lights[rand.Next(4)],x+col,row,rand.Next(1,3),1);
   }
   x+=width+rand.Next(0,3);
  }
 }
 protected override void OnRender(DrawingContext dc){
  if(ActualHeight<1 || ActualWidth<1)return;
  var scale=ActualHeight/64;
  dc.PushTransform(new MatrixTransform(scale,0,0,scale,ActualWidth-240*scale,0));
  var rand=new Random(305);
  for(int i=0;i<5;i++)Fill(dc,Sky[i],0,i*9,240,64-i*9);
  for(int i=0;i<36;i++){
   int x=rand.Next(56,239),y=rand.Next(1,24);
   Fill(dc,i%3==0?Gold:Glow,x,y,1,1);
   if(i%11==0){Fill(dc,Gold,x-1,y,3,1);Fill(dc,Gold,x,y-1,1,3);}
  }
  for(int j=-22;j<=22;j++){
   int extent=(int)Math.Round(Math.Sqrt(22*22-j*j));
   if(j==9 || j==14 || j==18)continue;
   Fill(dc,j<2?Gold:Lights[3],167-extent,32+j,2*extent+1,1);
  }
  for(int i=0;i<13;i++){
   int x=rand.Next(50,232),y=rand.Next(15,35);
   Fill(dc,i%2==0?Lights[1]:Far,x,y,rand.Next(6,23),1);
  }
  Buildings(dc,rand,Far,54,9,23,30);
  Fill(dc,Near,0,51,240,13);
  Buildings(dc,rand,Near,56,6,17,48);
  Tower(dc,126,21,32);
  Tower(dc,214,11,45);
  Buildings(dc,rand,Ink,64,5,19,45);
  Fill(dc,Ink,205,44,19,20);
  Fill(dc,Ink,207,41,14,4);
  for(int x=207;x<=221;x+=3)Fill(dc,Lights[1],x,46,2,1);
  var fade=new LinearGradientBrush();
  fade.StartPoint=new Point(0,0); fade.EndPoint=new Point(1,0);
  fade.GradientStops.Add(new GradientStop(Color.FromRgb(32,31,33),0));
  fade.GradientStops.Add(new GradientStop(Color.FromArgb(245,32,31,33),.34));
  fade.GradientStops.Add(new GradientStop(Color.FromArgb(0,32,31,33),1));
  Fill(dc,fade,0,0,146,64);
  dc.Pop();
 }
}
