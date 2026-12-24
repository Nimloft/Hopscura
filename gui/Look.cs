using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

// Light and dark, and the size of everything. Colours are written once, as the dark theme's, and looked up here for the
// light one. Brushes are shared and changed in place, so an open window follows at once.
partial class Desktop {
 static bool light;
 // WPF freezes plain brushes it finds in styles, and a frozen one cannot change. It leaves a bound one alone.
 public sealed class Ink:INotifyPropertyChanged {
  Color color;public SolidColorBrush Brush=new SolidColorBrush();public event PropertyChangedEventHandler PropertyChanged;
  public Color Color {get{return color;}set{color=value;if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs("Color"));}}
  public Ink(Color c){color=c;BindingOperations.SetBinding(Brush,SolidColorBrush.ColorProperty,new Binding("Color"){Source=this});}
 }
 static readonly Dictionary<string,Ink> Inks=new Dictionary<string,Ink>();
 static readonly Dictionary<string,string> Light=new[]{
  // Surfaces
  "#111112 #F6F4F2","#171719 #EFECE9","#19191B #F0EDEA","#202022 #FFFFFF","#242426 #FFFFFF","#2B2B2E #FFFFFF","#141415 #FBFAF9","#252528 #E2DDD9","#262629 #E3DED9","#303033 #E7E2DE",
  // Lines
  "#303032 #DDD8D4","#313133 #DDD8D4","#333335 #DDD8D4","#383739 #DDD8D4","#424245 #918A84","#454447 #C9C3BE","#484344 #C9C3BE","#4A494C #C9C3BE","#5E5D61 #6B655F","#6A686C #6B655F",
  // Text
  "#F7F6F5 #1E1B1A","#F8F7F6 #1E1B1A","#FAF8F6 #1E1B1A","#F2EFED #1E1B1A","#C9C5C2 #4F4A46","#C4C0BD #4F4A46","#BEB9B6 #5C5652","#B6B3B1 #5C5652","#B5B2B4 #5C5652","#A8A4A1 #5C5652","#A7A4A1 #5C5652","#A29C9C #5C5652","#8E8A8C #6F6964","#E8D9C4 #5B4522",
  // Accents. Orange text needs to be darker on white than on black.
  "#FF7745 #C2410C","#FF7847 #C2410C","#FF946C #B93A08","#FF7D4F #C2410C","#FFB49A #C2410C","#FFD2C1 #8A2D0B","#FFD9CB #8A2D0B","#FFC7B2 #A63A10","#91DDB1 #1B7A43","#FFC281 #8F5200",
  "#FF6025 #FF6025","#FF7A6B #FF7A6B","#180E0B #180E0B","#190D09 #190D09",
  // Tints and small parts
  "#3F2922 #FFE3D8","#4A2C22 #FFE3D8","#503025 #FFE3D8","#3F2B24 #FFE3D8","#373031 #F3E7E1","#302320 #FFEDE5","#3A2A17 #FFF1DC","#A45B40 #D98B6C","#4A3A35 #E8D5CC","#4B484C #B9B2AC",
  "#464548 #B9B2AC","#787578 #8A837D","#464649 #A8A19B","#E1DDDA #FFFFFF","#7C787A #8A837D","#FFFFFE #000000",
  // The map
  "#3D393C #D8D1CB","#FFF4D9 #8A5A34","#D9202022 #D9FFFFFF","#FF612B #D9480F","#55E3BE #0B8A6E",
  // The banner: text and buttons on it, then the sky, the sun, clouds, buildings and their windows
  "#201F21 #FFF4EC","#D6CDCA #5C5652","#CC191719 #CCFFFFFF","#3A3638 #F2DACB","#6B4B40 #B87A5C",
  "#311E20 #FDEDE2","#532622 #FEE3D0","#833325 #FFD8BD","#BD4527 #FFCCA8","#F35B25 #FFBF95","#FF702D #FFFFFF","#FFD49E #FFFFFF",
  "#FFD49D #FFF8E6","#FFC38C #FFEDC8","#FF9063 #FFFFFF","#753529 #FFEEE2","#753528 #F3CDB5","#332023 #E5B598","#191719 #D09A7C",
  "#9A4431 #FFE2CD","#FF9062 #FFF3E8","#F95F27 #FFD3AC","#FFC38B #FFF9F0"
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
 static Window ReadWindow(Stream file){
  string text;using(var r=new StreamReader(file))text=r.ReadToEnd();
  var names=new HashSet<string>();
  text=Regex.Replace(text,"\"(#[0-9A-Fa-f]{6})\"",m=>{string c=m.Groups[1].Value.ToUpperInvariant();names.Add(c);return "\"{DynamicResource c_"+c.Substring(1)+"}\"";});
  var w=(Window)XamlReader.Parse(text);
  foreach(var c in names)w.Resources["c_"+c.Substring(1)]=B(c);
  return w;
 }
 static int Registered(string key,string name,int fallback){object v=Registry.GetValue(@"HKEY_CURRENT_USER\"+key,name,null);return v is int?(int)v:fallback;}
 static string Theme(){string t=Value("Theme").Trim('"');return t=="light" || t=="dark"?t:"";}
 static readonly int[] Sizes={100,115,130,150};
 static double Zoom(){
  int n;if(int.TryParse(Value("TextSize"),out n) && Sizes.Contains(n))return n/100.0;
  return Math.Max(100,Math.Min(150,Registered(@"Software\Microsoft\Accessibility","TextScaleFactor",100)))/100.0;
 }
 double zoom=1;
 static void Recolour(bool on){light=on;foreach(var b in Inks)b.Value.Color=Shade(b.Key);}
 void ApplyLook(){
  string theme=Theme();
  Recolour(theme=="light" || (theme=="" && Registered(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",0)==1));
  // Tooltips open outside the window. The application freezes what it is given, so it gets copies.
  if(Application.Current!=null)foreach(var b in Inks.Where(x=>x.Key[0]=='#').ToList())Application.Current.Resources["c_"+b.Key.Substring(1)]=new SolidColorBrush(b.Value.Color);
  TitleBar();
  zoom=Zoom();
  Scale(Find<Grid>("Root"));
  var room=SystemParameters.WorkArea;
  window.MinWidth=Math.Min(920*zoom,room.Width);window.MinHeight=Math.Min(720*zoom,room.Height);
  if(mini!=null){mini.Close();mini=null;}
 }
 void Scale(FrameworkElement what){
  what.LayoutTransform=zoom==1?Transform.Identity:new ScaleTransform(zoom,zoom);
 }
 void TitleBar(){
  var handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;if(handle==IntPtr.Zero)return;
  int dark=light?0:1;
  if(DwmSetWindowAttribute(handle,20,ref dark,sizeof(int))!=0)DwmSetWindowAttribute(handle,19,ref dark,sizeof(int));
  // Windows 11 can match the title bar to the window. Earlier versions refuse, which is fine. -1 is Windows' own colour.
  int back=SystemParameters.HighContrast?-1:Native("#111112"),text=SystemParameters.HighContrast?-1:Native("#C9C5C2");
  DwmSetWindowAttribute(handle,35,ref back,sizeof(int));DwmSetWindowAttribute(handle,36,ref text,sizeof(int));
 }
 static int Native(string c){var x=Shade(c);return x.R|x.G<<8|x.B<<16;}

 // ---- Where the window was: left, top, width, height and whether it was maximised
 static int[] Spot(string text,Rect screens,double minWidth,double minHeight){
  var n=new int[5];var p=text.Trim('"').Split(',');
  if(p.Length!=5)return null;
  for(int i=0;i<5;i++)if(!int.TryParse(p[i],out n[i]))return null;
  n[2]=(int)Math.Min(screens.Width,Math.Max(minWidth,n[2]));n[3]=(int)Math.Min(screens.Height,Math.Max(minHeight,n[3]));
  // A screen may have been unplugged. Enough of the title bar must be in reach.
  return n[0]+n[2]<screens.Left+200 || n[0]>screens.Right-200 || n[1]<screens.Top-10 || n[1]>screens.Bottom-80?null:n;
 }
 void PlaceWindow(){
  var n=Spot(Value("WindowSpot"),new Rect(SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenTop,SystemParameters.VirtualScreenWidth,SystemParameters.VirtualScreenHeight),window.MinWidth,window.MinHeight);
  if(n==null)return;
  window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=n[0];window.Top=n[1];window.Width=n[2];window.Height=n[3];
  if(n[4]==1)window.WindowState=WindowState.Maximized;
 }
 void KeepPlace(){
  var r=window.RestoreBounds;
  if(r.IsEmpty || double.IsNaN(r.Left) || double.IsInfinity(r.Left) || r.Width<1)return;       // It was never shown.
  Save("WindowSpot",(int)r.Left+","+(int)r.Top+","+(int)r.Width+","+(int)r.Height+","+(window.WindowState==WindowState.Maximized?1:0));
 }
 void WatchLook(Application app){
  UserPreferenceChangedEventHandler changed=(o,e)=>window.Dispatcher.BeginInvoke(new Action(()=>Safe(ApplyLook)));
  SystemEvents.UserPreferenceChanged+=changed;app.Exit+=(o,e)=>SystemEvents.UserPreferenceChanged-=changed;
 }
 void LookCard(){
  var box=Box(content);Text(box,"Look",17,White,true);
  var pair=Columns(box,2);var a=Add(pair,new StackPanel());var b=Add(pair,new StackPanel());
  Label(a,"Theme");string now=Theme();
  var theme=Named(Choice(a,new[]{"Match Windows","Dark","Light"},now=="dark"?1:now=="light"?2:0),"Theme");
  theme.SelectionChanged+=(o,e)=>Safe(()=>{Save("Theme",new[]{"","dark","light"}[theme.SelectedIndex]);ApplyLook();});
  Label(b,"Text and window size");int n;int.TryParse(Value("TextSize"),out n);
  var size=Named(Choice(b,new[]{"Match Windows"}.Concat(Sizes.Select(s=>s+"%")),Array.IndexOf(Sizes,n)+1),"Text and window size");
  size.SelectionChanged+=(o,e)=>Safe(()=>{Save("TextSize",size.SelectedIndex==0?0:Sizes[size.SelectedIndex-1]);ApplyLook();});
  Gap(box,6);
  Setting(box,"Show the route map","Your country, the entry server and the exit on Overview. Drawn on this PC. Nothing is looked up.",Value("RouteMap")!="0",on=>Save("RouteMap",on?1:0));
  Setting(box,"Bunny runs while connecting","In the banner and on the route map. Stays still if animation is turned off in Windows. Stream Deck has its own setting.",Value("Bunny")!="0",on=>{Save("Bunny",on?1:0);ReadBunny();});
 }
}
