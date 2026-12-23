using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Map=System.Collections.Generic.Dictionary<string,object>;

// A small line of recent latency. NaN is a check that got no answer, shown as an amber dot at the bottom.
sealed class Spark : FrameworkElement {
 public const int Most=30,Least=5;                       // Fewer checks than that are only a dot.
 double[] points=new double[0];
 public void Show(double[] values){if(values.SequenceEqual(points))return;points=values;InvalidateVisual();}
 protected override void OnRender(DrawingContext dc){
  if(points.Length<Least || ActualWidth<20 || ActualHeight<8)return;
  var good=points.Where(p=>!double.IsNaN(p)).ToArray();
  double low=good.Length==0?0:good.Min(),high=good.Length==0?1:good.Max(),room=Math.Max(20,high-low),mid=(low+high)/2;     // Small wobbles stay small.
  double step=(ActualWidth-6)/(Math.Max(12,points.Length)-1),from=ActualWidth-3-step*(points.Length-1);
  Func<int,Point> at=i=>new Point(from+i*step,ActualHeight/2-(points[i]-mid)/room*(ActualHeight-8));
  var line=new StreamGeometry();
  using(var g=line.Open())for(int i=0;i<points.Length;i++){
   if(double.IsNaN(points[i]))continue;
   if(i==0 || double.IsNaN(points[i-1]))g.BeginFigure(at(i),false,false);else g.LineTo(at(i),true,true);
  }
  dc.DrawGeometry(null,new Pen(Desktop.B("#FF7745"),1.6){LineJoin=PenLineJoin.Round},line);
  for(int i=0;i<points.Length;i++)if(double.IsNaN(points[i]))dc.DrawEllipse(Desktop.B("#FFC281"),null,new Point(from+i*step,ActualHeight-3),2,2);
  int last=points.Length-1;if(!double.IsNaN(points[last]))dc.DrawEllipse(Desktop.B("#FF7745"),null,at(last),2.6,2.6);
 }
}

// The moving parts of the Overview: buttons for each hop, recent latency and the steps of a job. Also what wakes the app.
partial class Desktop {
 // ---- One entry server or the other
 Button newEntry;
 static void OnCard(Button b,bool primary){b.Background=primary?B("#FF6025"):Brushes.Transparent;b.Foreground=B(primary?"#180E0B":Accent);}
 static Button HopButton(Button b,string says){b.MinHeight=34;b.Padding=new Thickness(13,6,13,7);b.FontSize=13;ToolTipService.SetShowOnDisabled(b,true);return Named(b,says);}
 // For things that are there when wanted: only the words, until pointed at.
 static Button Soft(Button b,string says){HopButton(b,says);b.Padding=new Thickness(9,5,9,6);b.Margin=new Thickness(0,0,4,0);OnCard(b,false);return b;}
 // Obscura has to disconnect to change its first hop. With the kill switch on, nothing gets out in between.
 static bool EntryWarns(Map state,string answer){return answer.Trim('"')!="0" && S(state,"killSwitch")!="on";}
 void NewEntry(){
  if(S(state,"state")!="connected")throw new Exception("Connect first.");
  if(S(policy,"relay")!="")throw new Exception("Your rules always use entry server "+S(policy,"relay")+". Choose another one in the profile.");
  if(EntryWarns(state,Value("EntryWarning"))){
   int answer=Choose("Find a new entry server? This disconnects you for a few seconds and keeps your exit. The kill switch is off, so programs can use your normal connection until the VPN is back.",false,"Continue","Always continue");
   if(answer<0)return;
   if(answer==1)Save("EntryWarning",0);
  }
  Send(new Map{{"action","entry"}});
 }
 void UpdateHops(bool on,bool working,bool setup){
  bool show=!setup && (on || working),free=on && !busy && !setup;string pinned=S(policy,"relay");
  foreach(var b in new[]{newEntry,switchRoute,switchCity}){b.Visibility=show?Visibility.Visible:Visibility.Collapsed;b.IsEnabled=free;}
  newEntry.IsEnabled=free && pinned=="";
  newEntry.ToolTip=pinned!=""?"Your rules always use entry server "+pinned+". Choose another one in the profile."
   :"Keeps your exit and moves to the fastest other entry server. The VPN disconnects for a few seconds.";
  string used=on?UsedProfile():"";
  switchRoute.ToolTip="Connects to an exit you have not used in the last 30 minutes, with "+(used==""?"any exit outside your country":"your profile "+used)+".";
  switchCity.ToolTip="Moves to another server in "+S(state,"city","the city you are in")+". The connection drops for a few seconds.";
 }

 // ---- Recent latency on this route
 Spark spark;long sparkAt;string sparkRoute;
 static double[] Recent(List<Map> newestFirst,string relay,string server){
  return newestFirst.TakeWhile(x=>S(x,"relay")==relay && S(x,"exit")==server).Take(Spark.Most).Reverse().Select(x=>Val(x,"ms")==null?double.NaN:Num(x,"ms")).ToArray();
 }
 List<Map> RouteData(){
#if PREVIEW
  if(preview)return Enumerable.Range(0,60).Select(i=>new Map{{"ms",i==14?null:(object)(30+(int)(6*Math.Cos(i*.4))+(i%5)+(i%17==0?17:0))},
    {"time",Now-i*20000},{"entry",i<34?"BE":"DE"},{"country","NL"},{"relay",i<34?"BRU-001":"FRA-002"},{"exit","nl-ams-wg-006"}}).ToList();
#endif
  return Rows(Value("RouteSamples"));
 }
 void UpdateSpark(bool on){
  string route=on?S(state,"relay")+">"+S(state,"server"):"";long at=Num(state,"sampleAt");
  if(route==sparkRoute && at==sparkAt)return;
  sparkRoute=route;sparkAt=at;
  var points=on?Recent(RouteData(),S(state,"relay"),S(state,"server")):new double[0];
  spark.Visibility=points.Length<Spark.Least?Visibility.Collapsed:Visibility.Visible;spark.Show(points);
  var good=points.Where(p=>!double.IsNaN(p)).ToArray();int missed=points.Length-good.Length;
  spark.ToolTip="Last "+points.Length+" checks, one every 20 seconds"+(good.Length==0?"":"\nBetween "+good.Min()+" and "+good.Max()+" ms")+(missed==0?"":"\n"+missed+" got no answer");
 }

 // ---- Progress
 // The steps of a job, and which one it is on. Null when there is only one thing to do.
 static string[] JobSteps(Map stage,bool tests,out int at){
  string now=S(stage,"stage");bool entry=Yes(stage,"entry");
  var steps=entry?new[]{"Find an entry","Reconnect"}:tests || now=="test"?new[]{"Find exits","Test them","Connect"}:new[]{"Find an exit","Connect"};
  at=now=="connecting"?steps.Length-1:now=="test"?1:0;
  return steps;
 }
 StackPanel stepLine;string stepLook;
 void ShowSteps(bool working){
  int at=0;string[] steps=null;
  if(working && !cancelling && !disconnecting && lastAction!="connectExit" && lastAction!="disconnect")steps=JobSteps(Stage(),testing,out at);
  string look=steps==null?"":string.Join("|",steps)+at;
  stepLine.Visibility=steps==null?Visibility.Collapsed:Visibility.Visible;
  if(look==stepLook)return;
  stepLook=look;stepLine.Children.Clear();
  if(steps==null)return;
  for(int i=0;i<steps.Length;i++){
   if(i>0)Icon(stepLine,"\uE76C","#8E8A8C",9).Margin=new Thickness(9,1,9,0);
   if(i<at)Icon(stepLine,"\uE73E",Good,11).Margin=new Thickness(0,1,5,0);
   Text(stepLine,steps[i],13,i==at?White:i<at?Good:"#A8A4A1",i==at);
  }
 }
 // Glides to each new value. Connecting has no steps of its own, so the bar creeps instead of standing still.
 static void Glide(Border fill,double to,bool slow){
  if(Equals(fill.Tag,to))return;
  double from=fill.Tag==null?0:fill.Width;fill.Tag=to;
  if(preview1 || !SystemParameters.ClientAreaAnimation){fill.BeginAnimation(FrameworkElement.WidthProperty,null);fill.Width=to;return;}
  fill.BeginAnimation(FrameworkElement.WidthProperty,new DoubleAnimation(Math.Min(from,to),to,TimeSpan.FromMilliseconds(slow?6000:450)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
 }
 static void ResetBar(Border fill){if(fill.Tag==null)return;fill.Tag=null;fill.BeginAnimation(FrameworkElement.WidthProperty,null);fill.Width=0;}
#if PREVIEW
 static readonly bool preview1=true;                               // Pictures are taken at once, so nothing may still be moving.
#else
 static readonly bool preview1=false;
#endif

 // ---- Waking up when the helper writes something, instead of at the next second
 FileSystemWatcher watcher;DispatcherTimer soon;int skipped;
 void WatchFiles(){
  soon=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
  soon.Tick+=(o,e)=>{soon.Stop();Safe(Tick);};
  var names=new HashSet<string>(new[]{"state.json","status.json","run.json"},StringComparer.OrdinalIgnoreCase);
  // One write gives several events. The short wait takes them together, and lets the file be finished.
  FileSystemEventHandler changed=(o,e)=>{if(names.Contains(e.Name))window.Dispatcher.BeginInvoke(new Action(()=>{if(!soon.IsEnabled)soon.Start();}));};
  try{watcher=new FileSystemWatcher(dir){NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.FileName};watcher.Changed+=changed;watcher.Created+=changed;watcher.EnableRaisingEvents=true;}
  catch(Exception){watcher=null;}                        // The timer still looks every second.
 }
 // In the tray with nothing going on, a look every three seconds is enough. A change still wakes it.
 bool Resting(){
  if(watcher==null || Seen || busy || waiting || startUntil!=0 || (mini!=null && mini.IsVisible)){skipped=0;return false;}
  skipped=(skipped+1)%3;return skipped!=0;
 }
}
