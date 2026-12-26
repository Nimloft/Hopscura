using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// A country's flag. Windows has none of its own, so they are drawn here, simplified to
// what can be seen at this size. A country without a drawing gets a plain badge with the code.
sealed class FlagMark : Drawn {
 // h and v are stripes, "*2" makes one wider. Then shapes on top, in parts of the flag's width and height:
 // r = rectangle x,y,w,h. o = disc x,y,radius (of the height). s = star, as o, and its points when they are not five. t = triangle at the hoist, its depth. x = diagonals, their width. n = Nordic cross, its width (of the height).
 static readonly Dictionary<string,string> Known=new Dictionary<string,string>{
  {"AE","h 00732F FFFFFF 000000;r FF0000 0 0 .25 1"},{"AL","h E41E20;s 000000 .5 .5 .4"},{"AR","h 74ACDF FFFFFF 74ACDF;o F6B40E .5 .5 .14"},{"AT","h ED2939 FFFFFF ED2939"},
  {"AU","h 00247D;x FFFFFF .1 .5 .5;r FFFFFF 0 .17 .5 .16;r FFFFFF .19 0 .12 .5;r CF142B 0 .21 .5 .08;r CF142B .22 0 .06 .5;s FFFFFF .25 .77 .14;s FFFFFF .75 .2 .09;s FFFFFF .75 .82 .09;s FFFFFF .62 .47 .09;s FFFFFF .87 .42 .09"},
  {"BE","v 000000 FDDA24 EF3340"},{"BG","h FFFFFF 00966E D62612"},{"BR","h 009C3B;d FFDF00;o 002776 .5 .5 .25"},{"CA","v D52B1E FFFFFF*2 D52B1E;s D52B1E .5 .5 .32"},
  {"CH","h DA291C;r FFFFFF .43 .18 .14 .64;r FFFFFF .29 .4 .42 .2"},{"CL","h FFFFFF D52B1E;r 0039A6 0 0 .34 .5;s FFFFFF .17 .25 .15"},{"CO","h FCD116*2 003893 CE1126"},{"CY","h FFFFFF;o D57800 .5 .42 .22;r 4E5B31 .36 .72 .28 .08"},
  {"CZ","h FFFFFF D7141A;t 11457E .5"},{"DE","h 000000 DD0000 FFCE00"},{"DK","h C8102E;n FFFFFF .16"},{"EE","h 0072CE 000000 FFFFFF"},{"ES","h AA151B F1BF00*2 AA151B"},{"FI","h FFFFFF;n 002F6C .26"},{"FR","v 0055A4 FFFFFF EF4135"},
  {"GB","h 012169;x FFFFFF .2 1 1;x C8102E .08 1 1;r FFFFFF 0 .33 1 .34;r FFFFFF .39 0 .22 1;r C8102E 0 .4 1 .2;r C8102E .435 0 .13 1"},
  {"GR","h 0D5EAF FFFFFF 0D5EAF FFFFFF 0D5EAF FFFFFF 0D5EAF FFFFFF 0D5EAF;r 0D5EAF 0 0 .37 .556;r FFFFFF .148 0 .074 .556;r FFFFFF 0 .222 .37 .111"},{"HK","h DE2910;s FFFFFF .5 .5 .32"},{"HR","h FF0000 FFFFFF 171796;r FF0000 .38 .2 .24 .54;r FFFFFF .44 .2 .06 .18;r FFFFFF .56 .2 .06 .18;r FFFFFF .38 .38 .06 .18;r FFFFFF .5 .38 .06 .18;r FFFFFF .44 .56 .06 .18;r FFFFFF .56 .56 .06 .18"},
  {"HU","h CE2939 FFFFFF 477050"},{"ID","h FF0000 FFFFFF"},{"IE","v 169B62 FFFFFF FF883E"},{"IL","h FFFFFF 0038B8 FFFFFF*4 0038B8 FFFFFF;s 0038B8 .5 .5 .2 6"},{"IN","h FF9933 FFFFFF 138808;o 000080 .5 .5 .14"},{"IS","h 02529C;n FFFFFF .22;n DC1E35 .11"},
  {"IT","v 009246 FFFFFF CE2B37"},{"JP","h FFFFFF;o BC002D .5 .5 .3"},{"KR","h FFFFFF;o CD2E3A .5 .46 .22;o 0047A0 .5 .58 .16;r 141214 .14 .14 .13 .14;r 141214 .73 .14 .13 .14;r 141214 .14 .72 .13 .14;r 141214 .73 .72 .13 .14"},{"LT","h FDB913 006A44 C1272D"},{"LU","h EF3340 FFFFFF 00A3E0"},{"LV","h 9E3039*2 FFFFFF 9E3039*2"},
  {"MX","v 006847 FFFFFF CE1126;o 8C6A3A .5 .5 .14"},{"MY","h CC0001 FFFFFF CC0001 FFFFFF CC0001 FFFFFF CC0001 FFFFFF;r 010066 0 0 .5 .5;s FFCC00 .27 .25 .18"},{"NG","v 008751 FFFFFF 008751"},{"NL","h AE1C28 FFFFFF 21468B"},{"NO","h BA0C2F;n FFFFFF .25;n 00205B .125"},
  {"NZ","h 00247D;x FFFFFF .1 .5 .5;r FFFFFF 0 .17 .5 .16;r FFFFFF .19 0 .12 .5;r CF142B 0 .21 .5 .08;r CF142B .22 0 .06 .5;s CC142B .75 .2 .1;s CC142B .75 .8 .1;s CC142B .63 .45 .1;s CC142B .87 .42 .1"},{"PE","v D91023 FFFFFF D91023"},
  {"PH","h 0038A8 CE1126;t FFFFFF .5;o FCD116 .16 .5 .13"},{"PL","h FFFFFF DC143C"},{"PT","v 006600*2 FF0000*3;o FFFF00 .4 .5 .2"},{"RO","v 002B7F FCD116 CE1126"},{"RS","h C6363C 0C4076 FFFFFF"},{"SE","h 006AA7;n FECC00 .2"},{"SG","h EF3340 FFFFFF;o FFFFFF .2 .25 .17;o EF3340 .26 .25 .15"},
  {"SI","h FFFFFF 005DA4 ED1C24;r 005DA4 .16 .2 .15 .3"},{"SK","h FFFFFF 0B4EA2 EE1C25;r FFFFFF .14 .22 .26 .58;r EE1C25 .16 .25 .22 .52;r FFFFFF .25 .3 .04 .36;r FFFFFF .2 .4 .14 .06"},{"TH","h A51931 F4F5F8 2D2A4A*2 F4F5F8 A51931"},{"TR","h E30A17;o FFFFFF .36 .5 .27;o E30A17 .42 .5 .21;s FFFFFF .6 .5 .13"},{"TW","h FE0000;r 000095 0 0 .5 .5;o FFFFFF .25 .25 .15"},
  {"UA","h 0057B7 FFD700"},{"US","h B22234 FFFFFF B22234 FFFFFF B22234 FFFFFF B22234 FFFFFF B22234 FFFFFF B22234 FFFFFF B22234;r 3C3B6E 0 0 .42 .54"},{"VN","h DA251D;s FFFF00 .5 .5 .32"},{"ZA","h E03C31 FFFFFF*.3 007749 FFFFFF*.3 001489;t FFB81C .5;t 000000 .38"}};
 public static bool Has(string code){return Known.ContainsKey(code);}
 public static IEnumerable<string> Codes {get{return Known.Keys;}}
 string text="";
 public string Text {get{return text;}set{if(value==text)return;text=value;AutomationProperties.SetName(this,Desktop.LandOf(text));ToolTip=Desktop.LandOf(text);InvalidateVisual();}}
 public FlagMark(double width){Width=width;Height=Math.Round(width*2/3);}
 public object ToolTip {set{Avalonia.Controls.ToolTip.SetTip(this,value);}}
 // The flag's own colours, the same in the light theme.
 static readonly Dictionary<string,Brush> paints=new Dictionary<string,Brush>();
 static Brush Paint(string hex){Brush b;if(!paints.TryGetValue(hex,out b))paints[hex]=b=(SolidColorBrush)new BrushConverter().ConvertFromString("#"+hex);return b;}
 static double N(string s){return double.Parse(s,CultureInfo.InvariantCulture);}
 static void Fill(DrawingContext dc,Brush color,params Point[] at){
  var shape=new StreamGeometry();using(var g=shape.Open()){g.BeginFigure(at[0],true,true);foreach(var p in at.Skip(1))g.LineTo(p,true,true);}
  dc.DrawGeometry(color,null,shape);
 }
 protected override void OnRender(DrawingContext dc){
  double w=ActualWidth,h=ActualHeight;if(w<8 || h<6)return;
  string spec;var box=new Rect(0,0,w,h);bool known=Known.TryGetValue(text,out spec);
  if(!known)dc.DrawRoundedRectangle(Desktop.B("#373031"),null,box,4,4);
  else{
   dc.PushClip(new RectangleGeometry(box,4,4));
   foreach(var part in spec.Split(';')){
    var a=part.Split(' ');
    if(a[0]=="h" || a[0]=="v"){
     var each=a.Skip(1).Select(s=>s.Split('*')).ToArray();Func<string[],double> size=s=>s.Length>1?N(s[1]):1;double all=each.Sum(size),at=0;
     // Each stripe goes on to the far edge and the next one covers it, so no line shows between them.
     foreach(var s in each){dc.DrawRectangle(Paint(s[0]),null,a[0]=="h"?new Rect(0,at*h,w,h-at*h):new Rect(at*w,0,w-at*w,h));at+=size(s)/all;}
     continue;
    }
    var color=Paint(a[1]);var n=a.Skip(2).Select(N).ToArray();
    if(a[0]=="r")dc.DrawRectangle(color,null,new Rect(n[0]*w,n[1]*h,n[2]*w,n[3]*h));
    else if(a[0]=="o")dc.DrawEllipse(color,null,new Point(n[0]*w,n[1]*h),n[2]*h,n[2]*h);
    else if(a[0]=="s")Fill(dc,color,Enumerable.Range(0,n.Length>3?12:10).Select(i=>{double turn=(i*(n.Length>3?30:36)-90)*Math.PI/180,r=n[2]*h*(i%2==0?1:n.Length>3?.58:.42);return new Point(n[0]*w+r*Math.Cos(turn),n[1]*h+r*Math.Sin(turn));}).ToArray());
    else if(a[0]=="t")Fill(dc,color,new Point(0,0),new Point(n[0]*w,h/2),new Point(0,h));
    else if(a[0]=="d")Fill(dc,color,new Point(w*.08,h/2),new Point(w/2,h*.1),new Point(w*.92,h/2),new Point(w/2,h*.9));
    else if(a[0]=="n"){double t=n[0]*h;dc.DrawRectangle(color,null,new Rect(w*.37-t/2,0,t,h));dc.DrawRectangle(color,null,new Rect(0,h/2-t/2,w,t));}
    else if(a[0]=="x"){double t=n[0]*h/2,x=n[1]*w,y=n[2]*h;Fill(dc,color,new Point(0,-t),new Point(x,y-t),new Point(x,y+t),new Point(0,t));Fill(dc,color,new Point(x,-t),new Point(0,y-t),new Point(0,y+t),new Point(x,t));}
   }
   dc.Pop();
  }
  if(!known){
   var letters=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,Os.Win?new Typeface("Segoe UI",FontStyle.Normal,FontWeight.Bold):new Typeface("fonts:Inter#Inter",FontStyle.Normal,FontWeight.Bold),h*.56,Desktop.B("#F8F7F6"));
   dc.DrawText(letters,new Point((w-letters.Width)/2,(h-letters.Height)/2));
  }
  dc.DrawRoundedRectangle(null,new Pen(Desktop.B("#454447"),1),new Rect(.5,.5,w-1,h-1),4,4);
 }
}
partial class Desktop {internal static string LandOf(string code){return code.Length==2?CountryName(code):"";}}
// The dashed line of the route, on the panel of Overview.
sealed class Wire : Drawn {
 Brush ink;
 public void Show(Brush color){if(ReferenceEquals(color,ink))return;ink=color;InvalidateVisual();}
 protected override void OnRender(DrawingContext dc){if(ink!=null)for(double x=0;x+6<=ActualWidth;x+=10)dc.DrawRectangle(ink,null,new Rect(x,0,6,ActualHeight));}
}
