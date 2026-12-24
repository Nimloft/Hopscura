using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

// Speed (measurements are called benchmarks where they are stored) and route history.
partial class Desktop {
 const int SpeedShown=5;
 void SpeedTest(){Send(new Map{{"action","speed"}});}
 void Benchmarks(){
  var rows=Rows(Value("Benchmarks"));
#if PREVIEW
  if(preview && S(state,"server")!="")rows=Enumerable.Range(0,5).Select(i=>new Map{{"time",Now-i*(i<2?9000000L:70000000L)},{"relay",i%2==0?"BRU-001":"PAR-002"},{"exit",new[]{"nl-ams-wg-006","be-bru-wg-101","de-fra-wg-402","nl-ams-wg-006","ie-dub-wg-101"}[i]},{"ms",31+i*4},{"jitter",1.2+i*.4},{"failed",0},{"attempts",5},{"down",i==4?null:(object)(412-i*57)},{"up",i==4?null:(object)(96-i*9)}}).ToList();
#endif
  var one=Box(content);var head=Add(one,new DockPanel());
  runSpeed=Btn(Line(head),"Test speed",SpeedTest);runSpeed.Margin=new Thickness(0);DockPanel.SetDock((UIElement)runSpeed.Parent,Dock.Right);
  Text(head,"Speed of this exit",17,White,true);
  Hint(one,"Measures latency, download and upload without reconnecting. Uses about 35 MB and Cloudflare's speed test servers.");Gap(one,6);
  var speeds=Columns(one,3);
  speedRowsMine=rows;mineDown=Metric(speeds,"\uE74B","Download");mineUp=Metric(speeds,"\uE74A","Upload");mineMs=Metric(speeds,"\uE9D9","Latency");ShowSpeed();
  var b=Box(content);
  Title(b,b,"Compare three routes","It takes five readings on each exit.");
  Hint(b,"Connects to three exits in turn and stays on the best one. Your VPN drops briefly between exits.");
  Gap(b);
  CheckBox withSpeed=null;
  var d=Add(b,new DockPanel());var right=Line(d);DockPanel.SetDock(right,Dock.Right);
  runBenchmark=Btn(right,"Compare routes",()=>{MustBeFree();if(Ask("Compare three routes? This interrupts your connection a few times and can change your exit."+(withSpeed.IsChecked==true?" The speed tests use about 105 MB.":""),"Compare routes"))Connect(LastProfile(),true,false,withSpeed.IsChecked==true);},true);runBenchmark.Margin=new Thickness(0);
  selected=ProfileChoice(d);
  withSpeed=Check(b,"Also test download and upload, and stay on the fastest download",Value("SpeedCompare")=="1");withSpeed.Margin=new Thickness(0,14,0,0);
  withSpeed.Checked+=(o,e)=>Save("SpeedCompare",1);withSpeed.Unchecked+=(o,e)=>Save("SpeedCompare",0);
  benchmarkStep=Text(b,"",13,Muted);benchmarkStep.Margin=new Thickness(0,8,0,4);
  benchmarkBar=Bar(b,285,out benchmarkFill);benchmarkBar.Visibility=benchmarkStep.Visibility=Visibility.Collapsed;
  if(rows.Count==0){Empty(content,"\uE9D9","No results yet","Test this exit or compare three to see latency and speed for each route.");return;}
  var table=Box(content);
  Text(table,"Recent measurements",17,White,true);Gap(table,8);
  Header(table,new[]{"When","Entry → exit","Latency","Jitter","↓ Mbps","↑ Mbps","Failed"});
  Action<IEnumerable<Map>> show=some=>{foreach(var x in some)
   Header(table,new[]{Stamp(x,"time"),S(x,"relay")+" → "+S(x,"exit"),Ms(x,"ms"),Ms(x,"jitter"),Rate(x,"down",false),Rate(x,"up",false),S(x,"failed")+"/"+S(x,"attempts")},false);};
  show(rows.Take(SpeedShown));
  if(rows.Count<=SpeedShown)return;
  var more=Line(content);more.HorizontalAlignment=HorizontalAlignment.Center;more.Margin=new Thickness(0,0,0,14);
  Btn(more,"Show more",()=>{show(rows.Skip(SpeedShown).Take(30-SpeedShown));more.Visibility=Visibility.Collapsed;}).Margin=new Thickness(0);
 }
 // Follows the exit: a job can end a moment before the monitor reports the new one.
 List<Map> speedRowsMine;TextBlock mineDown,mineUp,mineMs;string mineServer;
 void ShowSpeed(){
  mineServer=S(state,"server");
  var mine=speedRowsMine.FirstOrDefault(x=>S(x,"exit")==mineServer && Val(x,"down")!=null);
  mineDown.Text=Rate(mine,"down",true);mineUp.Text=Rate(mine,"up",true);mineMs.Text=mine==null?"—":Ms(mine,"ms");
 }
 static string Rate(Map m,string k,bool unit){return m==null || Val(m,k)==null?"—":S(m,k)+(unit?" Mbps":"");}
 static string Ms(Map m,string k){return Val(m,k)==null?"—":S(m,k)+" ms";}
 void History(){
  weekHost=Add(content,new StackPanel());weekLook=hourLook=reachLook=null;latencyBars=null;
  if(RouteData().Count==0){
   Empty(content,"\uE81C","No route history yet","Keep Stream Deck or the app open while connected. The monitor samples your route every 20 seconds.");
   Btn(Line(content),"Back to overview",()=>Open(0));UpdateHistory();return;
  }
  var box=Box(content);
  Text(box,"Tunnel latency",17,White,true);
  Gap(box,15);
  var metrics=Columns(box,3);
  latencyFacts=new[]{Metric(metrics,"\uE9D9","Average"),Metric(metrics,"\uE74B","Lowest"),Metric(metrics,"\uE74A","Highest")};Gap(box,10);
  Hint(box,"Latest 60 samples, collected every 20 seconds. Amber marks a failed check.");
  var chart=Columns(box,60);chart.Gap=0;chart.Height=92;chart.Margin=new Thickness(0,14,0,8);
  latencyBars=Enumerable.Range(0,60).Select(i=>Add(chart,new Border{VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(1,0,1,0),CornerRadius=new CornerRadius(2)})).ToArray();
  var axis=Add(box,new DockPanel());
  var latest=Mono(axis,"Latest",Muted,12);DockPanel.SetDock(latest,Dock.Right);
  historyFrom=Mono(axis,"",Muted,12);
  HourCard();
  var table=Group(content,"Route reliability",()=>"Every route, with its failed checks").Body;
  Hint(table,"Up to 720 samples on this PC. Failed counts checks that got no answer.");Gap(table);
  Header(table,new[]{"Countries","Entry → exit","Average","Samples","Failed"});
  reachRows=Add(table,new StackPanel());
  Btn(Line(content),"Clear route data",()=>{if(Ask("Clear all route data? This removes route samples, measurements, daily summaries, exit times and entry server times. It cannot be undone.","Clear data",true)){foreach(var k in new[]{"RouteSamples","Benchmarks","Days","ExitHours","EntryTimings"})Save(k,new object[0]);File.Delete(F("routes.ndjson"));Open(4);}});
  UpdateHistory();
 }
 void UpdateHistory(){
  historyTime=Num(state,"sampleAt");
  string days=Value("Days");if(days!=weekLook){weekLook=days;weekHost.Children.Clear();WeekCard(weekHost);}
  var data=RouteData();
  if(data.Count==0 || latencyBars==null){if(data.Count>0 || latencyBars!=null)Open(4);return;}
  var last=data.Take(60).ToList();
  var points=last.Where(x=>Val(x,"ms")!=null).Select(x=>Num(x,"ms")).ToArray();
  latencyFacts[0].Text=points.Length==0?"—":Math.Round(points.Average())+" ms";
  latencyFacts[1].Text=points.Length==0?"—":points.Min()+" ms";
  latencyFacts[2].Text=points.Length==0?"—":points.Max()+" ms";
  double max=Math.Max(50,last.Max(x=>Num(x,"ms")));
  for(int i=0;i<60;i++){
   var bar=latencyBars[59-i];bar.Visibility=i<last.Count?Visibility.Visible:Visibility.Hidden;
   if(i>=last.Count)continue;
   var x=last[i];long ms=Num(x,"ms");
   bar.Background=B(ms>0?Accent:Amber);bar.Height=ms>0?Math.Max(4,90*ms/max):6;bar.ToolTip=S(x,"relay")+" → "+S(x,"exit")+" · "+Ms(x,"ms");
  }
  historyFrom.Text=Stamp(last[last.Count-1],"time");
  FillHours();
  var routes=data.GroupBy(x=>S(x,"relay")+" → "+S(x,"exit")).Select(g=>{
   var ok=g.Where(z=>Val(z,"ms")!=null).ToList();
   return new[]{S(g.First(),"entry")+" → "+S(g.First(),"country"),g.Key,ok.Count>0?Math.Round(ok.Average(z=>Num(z,"ms")))+" ms":"—",g.Count().ToString(),(g.Count()-ok.Count).ToString()};
  }).ToList();
  string look=string.Join("|",routes.Select(r=>r[1]));
  if(look!=reachLook){reachLook=look;reachRows.Children.Clear();foreach(var r in routes)Header(reachRows,r,false);return;}
  var lines=reachRows.Children.OfType<Grid>().ToList();
  for(int i=0;i<routes.Count;i++)for(int k=0;k<5;k++){var t=(TextBlock)lines[i].Children[k];t.Text=routes[i][k];t.Foreground=B(t.Text=="—"?Muted:White);}
 }
}
