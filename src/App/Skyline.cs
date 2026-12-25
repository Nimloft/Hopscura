using System;
using System.Linq;

// A fixed pixel grid keeps the skyline crisp as the window changes size.
sealed class Skyline : Drawn {
 // Sunset in the dark theme, daylight in the light one. Look.cs has both colours of each.
 static readonly Brush Ink=Desktop.B("#191719"),Near=Desktop.B("#332023"),Far=Desktop.B("#753528"),Glow=Desktop.B("#FF702D"),Star=Desktop.B("#FFD49E"),Sun=Desktop.B("#FFD49D"),Low=Desktop.B("#FFC38C"),Cloud=Desktop.B("#FF9063"),Haze=Desktop.B("#753529");
 static readonly Brush[] Lights="#9A4431 #FF9062 #F95F27 #FFC38B".Split(' ').Select(Desktop.B).ToArray();
 static readonly Brush[] Sky="#311E20 #532622 #833325 #BD4527 #F35B25".Split(' ').Select(Desktop.B).ToArray();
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
  Fill(dc,Ink,x,tip-6,1,7); Fill(dc,Star,x,tip-7,1,1);
 }
 static void Buildings(DrawingContext dc,Random rand,Brush wall,int baseline,int min,int max,int start){
  for(int x=start;x<Wide;){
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
 const int Wide=284;                                    // The sun is left of the button, which is as orange as the sunset. Behind the button it is evening.
 static DrawingGroup picture;                           // Always the same, so it is only made once.
 protected override void OnRender(DrawingContext dc){
  if(ActualHeight<1 || ActualWidth<1)return;
  var scale=ActualHeight/64;
  if(picture==null){picture=new DrawingGroup();using(var d=picture.Open())Draw(d);}
  dc.PushTransform(new MatrixTransform(scale,0,0,scale,ActualWidth-Wide*scale,0));
  dc.DrawDrawing(picture);
  dc.Pop();
 }
 static void Draw(DrawingContext dc){
  var rand=new Random(305);
  for(int i=0;i<5;i++)Fill(dc,Sky[i],0,i*9,Wide,64-i*9);
  for(int i=0;i<42;i++){
   int x=rand.Next(56,Wide-1),y=rand.Next(1,24);
   Fill(dc,i%3==0?Star:Glow,x,y,1,1);
   if(i%11==0){Fill(dc,Star,x-1,y,3,1);Fill(dc,Star,x,y-1,1,3);}
  }
  for(int j=-22;j<=22;j++){
   int extent=(int)Math.Round(Math.Sqrt(22*22-j*j));
   if(j==9 || j==14 || j==18)continue;
   Fill(dc,j<2?Sun:Low,167-extent,32+j,2*extent+1,1);
  }
  for(int i=0;i<13;i++){
   int x=rand.Next(50,232),y=rand.Next(15,35);
   Fill(dc,i%2==0?Cloud:Haze,x,y,rand.Next(6,23),1);
  }
  Buildings(dc,rand,Far,54,9,23,30);
  var dusk=new LinearGradientBrush();
  dusk.StartPoint=new RelativePoint(0,0,RelativeUnit.Relative); dusk.EndPoint=new RelativePoint(1,0,RelativeUnit.Relative);
  dusk.GradientStops.Add(new GradientStop(Color.FromArgb(0,0,0,0),0));
  dusk.GradientStops.Add(new GradientStop(Color.FromArgb(150,0,0,0),.4));
  dusk.GradientStops.Add(new GradientStop(Color.FromArgb(225,0,0,0),1));
  dc.PushOpacityMask(dusk,new Rect(186,0,Wide-186,64));Fill(dc,Desktop.B("#201F21"),186,0,Wide-186,64);dc.Pop();
  Fill(dc,Near,0,51,Wide,13);
  Buildings(dc,rand,Near,56,6,17,48);
  Tower(dc,126,21,32);
  Buildings(dc,rand,Ink,64,5,19,45);
  Fill(dc,Ink,205,44,19,20);
  Fill(dc,Ink,207,41,14,4);
  for(int x=207;x<=221;x+=3)Fill(dc,Lights[1],x,46,2,1);
  var fade=new LinearGradientBrush();
  fade.StartPoint=new RelativePoint(0,0,RelativeUnit.Relative); fade.EndPoint=new RelativePoint(1,0,RelativeUnit.Relative);
  fade.GradientStops.Add(new GradientStop(Color.FromArgb(255,0,0,0),0));
  fade.GradientStops.Add(new GradientStop(Color.FromArgb(245,0,0,0),.34));
  fade.GradientStops.Add(new GradientStop(Color.FromArgb(0,0,0,0),1));
  dc.PushOpacityMask(fade,new Rect(0,0,146,64));Fill(dc,Desktop.B("#201F21"),0,0,146,64);dc.Pop();
 }
}
