using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// Light and dark, and the size of everything. Colours are written once, as the dark theme's, and looked up here for the
// light one. Brushes are shared and changed in place, so an open window follows at once.
partial class Desktop {
 static bool light;
 // WPF freezes plain brushes it finds in styles, and a frozen one cannot change. It leaves a bound one alone.
 public sealed class Ink:INotifyPropertyChanged {
  Color color;public SolidColorBrush Brush=new SolidColorBrush();public event PropertyChangedEventHandler PropertyChanged;
  public Color Color {get{return color;}set{color=value;Brush.Color=value;if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Color"));}}
  public Ink(Color c){Color=c;}
 }
 static readonly Dictionary<string,Ink> Inks=new Dictionary<string,Ink>();
 static readonly Dictionary<string,string> Light=new[]{
  // Surfaces
  "#000000 #F3EEE6","#0B0A0A #FFFFFF","#141211 #FBF8F3","#1B1918 #FFFFFF","#211F1E #E9E1D5","#2C2927 #DFD5C6","#2C1A12 #FFE2D3","#38221A #FFD6C2","#241A0E #FFF1D6",
  // Lines and edges
  "#2A2826 #DED5C8","#3A3735 #CFC5B6","#454240 #F7F2EA","#121110 #CDC2B1","#45413D #8F867A","#8A4023 #E07A4E","#120804 #F0C4AE","#FFA27F #FFB193","#C7461A #C7461A","#FFFFFD #4A443E","#C4BDB2 #000000",
  // Text. "#010101" is what is drawn on the cream of a switch or of Disconnect, which is dark on paper.
  "#F5F1EA #1C1815","#FFF4D9 #1C1815","#CFC9C0 #4A443D","#DDD7CD #2B2622","#A8A29A #645D55","#8A847C #7D766D","#171310 #171310","#010101 #F3EEE6","#FEFEFE #000000",
  // Accents. Orange text needs to be darker on paper than on black.
  "#FF6A33 #FF6A33","#FF8A5C #B8400F","#FFC94A #8A5A00","#F2555A #F2555A",
  // The map, and the bunny on it
  "#2A2827 #DDD4C6","#6B6660 #A89E90","#FFF4DA #8A5A34"
 }.ToDictionary(x=>x.Split(' ')[0],x=>x.Split(' ')[1]);
 static Color Shade(string c){
  string other=c;
  if(c[0]=='!')other=c.Substring(1);                    // The same in both themes.
  else if(light && !Light.TryGetValue(c,out other)){
#if PREVIEW
   throw new Exception("No light colour for "+c);
#else
   other=c;
#endif
  }
  return (Color)ColorConverter.ConvertFromString(other);
 }
 internal static Brush B(string c){
  Ink ink;if(!Inks.TryGetValue(c,out ink))Inks[c]=ink=new Ink(Shade(c));
  return ink.Brush;
 }
 // The window's file names its colours the same way. Each becomes a resource that uses the shared brush.
 static int Registered(string key,string name,int fallback){object v=Registry.GetValue(@"HKEY_CURRENT_USER\"+key,name,null);return v is int?(int)v:fallback;}
 static string Theme(){string t=Value("Theme").Trim('"');return t=="light" || t=="dark"?t:"";}
 static readonly int[] Sizes={100,115,130,150};
 static double Zoom(){
  int n;if(int.TryParse(Value("TextSize"),out n) && Sizes.Contains(n))return n/100.0;
  return Math.Max(100,Math.Min(150,Registered(@"Software\Microsoft\Accessibility","TextScaleFactor",100)))/100.0;
 }
 double zoom=1;
 internal static Color Ground(){return Shade("#000000");}
 internal static double Larger=1;internal static bool Still {get{return preview1 || !SystemParameters.ClientAreaAnimation;}}
 static void Recolour(bool on){light=on;foreach(var b in Inks)b.Value.Color=Shade(b.Key);}
 void ApplyLook(){
  string theme=Theme();
  Recolour(theme=="light" || (theme=="" && Registered(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",0)==1));
  // Tooltips open outside the window. The application freezes what it is given, so it gets copies.
  if(Application.Current!=null)foreach(var b in Inks.Where(x=>x.Key[0]=='#').ToList())Application.Current.Resources["c_"+b.Key.Substring(1)]=new SolidColorBrush(b.Value.Color);
  TitleBar();if(map!=null)map.InvalidateVisual();
  zoom=Zoom();
  Scale(Find<Grid>("Root"));
  var room=SystemParameters.WorkArea;
  window.MinWidth=Math.Min(920*zoom,room.Width);window.MinHeight=Math.Min(720*zoom,room.Height);
  if(mini!=null){mini.Close();mini=null;}
 }
 void Scale(FrameworkElement what){
  Larger=zoom;what.LayoutTransform=zoom==1?Transform.Identity:new ScaleTransform(zoom,zoom);
 }

 // ---- Where the window was: left, top, width, height and whether it was maximised
 // The place is in pixels and the size in the app's own units, because each screen has its own scale.
 (PixelRect Area,double Scale)[] AllScreens(){return window.Screens.All.Select(s=>(s.Bounds,s.Scaling)).ToArray();}
 // The screen with most of the top of a window at that place. None if it cannot be reached there, such as when a screen was unplugged.
 static int ScreenAt((PixelRect Area,double Scale)[] screens,int x,int y,double wide){
  int best=-1;double most=199;
  for(int i=0;i<screens.Length;i++){
   var a=screens[i].Area;double part=Math.Min(a.Right,x+wide*screens[i].Scale)-Math.Max(a.X,x);
   if(part>most && y>=a.Y-10 && y<=a.Bottom-80){best=i;most=part;}
  }
  return best;
 }
 static int[] Spot(string text,(PixelRect Area,double Scale)[] screens,double minWidth,double minHeight){
  var n=new int[5];var p=text.Trim('"').Split(',');
  if(p.Length!=5)return null;
  for(int i=0;i<5;i++)if(!int.TryParse(p[i],out n[i]))return null;
  int at=ScreenAt(screens,n[0],n[1],Math.Max(minWidth,n[2]));if(at<0)return null;
  n[2]=(int)Math.Min(screens[at].Area.Width/screens[at].Scale,Math.Max(minWidth,n[2]));n[3]=(int)Math.Min(screens[at].Area.Height/screens[at].Scale,Math.Max(minHeight,n[3]));
  return n;
 }
 void PlaceWindow(){
  var n=Spot(Value("WindowSpot"),AllScreens(),window.MinWidth,window.MinHeight);
  // The usual size may be more than a small screen has.
  if(n==null){var room=SystemParameters.WorkArea;window.Width=Math.Min(window.Width,room.Width);window.Height=Math.Min(window.Height,room.Height-30);return;}
  window.WindowStartupLocation=WindowStartupLocation.Manual;window.Position=new PixelPoint(n[0],n[1]);window.Width=n[2];window.Height=n[3];window.RestoreBounds=new Rect(n[0],n[1],n[2],n[3]);
  if(n[4]==1)window.WindowState=WindowState.Maximized;
 }
 void KeepPlace(){
  var r=window.RestoreBounds;
  if(r.IsEmpty || double.IsNaN(r.Left) || double.IsInfinity(r.Left) || r.Width<1)return;       // It was never shown.
  Save("WindowSpot",(int)r.Left+","+(int)r.Top+","+(int)r.Width+","+(int)r.Height+","+(window.WindowState==WindowState.Maximized?1:0));
 }
 void LookCard(Panel to){
  var box=Box(to);Text(box,"Look",17,White,true);
  var pair=Columns(box,2);var a=Add(pair,new StackPanel());var b=Add(pair,new StackPanel());
  Label(a,"Theme");string now=Theme();
  var theme=Named(Choice(a,new[]{(Os.Win?"Match Windows":"Match desktop"),"Dark","Light"},now=="dark"?1:now=="light"?2:0),"Theme");
  theme.SelectionChanged+=(o,e)=>Safe(()=>{Save("Theme",new[]{"","dark","light"}[theme.SelectedIndex]);ApplyLook();});
  Label(b,"Text and window size");int n;int.TryParse(Value("TextSize"),out n);
  var size=Named(Choice(b,new[]{(Os.Win?"Match Windows":"Match desktop")}.Concat(Sizes.Select(s=>s+"%")),Array.IndexOf(Sizes,n)+1),"Text and window size");
  size.SelectionChanged+=(o,e)=>Safe(()=>{Save("TextSize",size.SelectedIndex==0?0:Sizes[size.SelectedIndex-1]);ApplyLook();});
  Gap(box,6);
  Setting(box,"Show the route map","On Overview. Drawn on this PC. Nothing is looked up.",Value("RouteMap")!="0",on=>Save("RouteMap",on?1:0));
 }
}
