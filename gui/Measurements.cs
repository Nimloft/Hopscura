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

// The Benchmarks and Route history pages.
partial class Desktop {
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
  Text(b,"Compare three routes",17,White,true);
  Hint(b,"Connects to three exits in turn, takes five readings on each, then stays on the best one. Your VPN drops briefly between exits.");
  Gap(b);
  CheckBox withSpeed=null;
  var d=Add(b,new DockPanel());var right=Line(d);DockPanel.SetDock(right,Dock.Right);
  runBenchmark=Btn(right,"Run benchmark",()=>{if(Ask("Run the benchmark? It interrupts your connection a few times and can change your exit."+(withSpeed.IsChecked==true?" The speed tests use about 105 MB.":""),"Run benchmark"))Connect(LastProfile(),true,false,withSpeed.IsChecked==true);},true);runBenchmark.Margin=new Thickness(0);
  selected=ProfileChoice(d);
  withSpeed=Check(b,"Also test download and upload, and stay on the fastest download",Value("SpeedCompare")=="1");withSpeed.Margin=new Thickness(0,14,0,0);
  withSpeed.Checked+=(o,e)=>Save("SpeedCompare",1);withSpeed.Unchecked+=(o,e)=>Save("SpeedCompare",0);
  benchmarkStep=Text(b,"",13,Muted);benchmarkStep.Margin=new Thickness(0,8,0,4);
  benchmarkBar=Bar(b,285,out benchmarkFill);benchmarkBar.Visibility=benchmarkStep.Visibility=Visibility.Collapsed;
  if(rows.Count==0){Empty(content,"\uE9D9","No benchmarks yet","Test this exit or compare three to see latency and speed for each route.");return;}
  var table=Box(content);
  Text(table,"Recent measurements",17,White,true);Gap(table,8);
  Header(table,new[]{"When","Relay → exit","Latency","Jitter","Down","Up","Failed"});
  foreach(var x in rows.Take(30)){
   Header(table,new[]{Stamp(x,"time"),S(x,"relay")+" → "+S(x,"exit"),Ms(x,"ms"),Ms(x,"jitter"),Rate(x,"down",false),Rate(x,"up",false),S(x,"failed")+"/"+S(x,"attempts")},false);
  }
  if(rows.Take(30).Any(x=>Val(x,"down")!=null))Hint(table,"Down and Up are in Mbps.");
 }
 // Follows the exit: a job can end a moment before the monitor reports the new one.
 List<Map> speedRowsMine;TextBlock mineDown,mineUp,mineMs;string mineServer;
 void ShowSpeed(){
  mineServer=S(state,"server");
  var mine=speedRowsMine.FirstOrDefault(x=>S(x,"exit")==mineServer && Val(x,"down")!=null);
  mineDown.Text=Rate(mine,"down",true);mineUp.Text=Rate(mine,"up",true);mineMs.Text=mine==null?"—":Ms(mine,"ms");
 }
 void History(){
  historyTime=Num(state,"sampleAt");
  var data=RouteSamples(F("routes.ndjson"),Value("RouteSamples"));
#if PREVIEW
  if(preview) {
   data=Enumerable.Range(0,60).Select(i=>new Map{{"ms",i==14?null:(object)(30+(int)(6*Math.Cos(i*.4))+(i%5)+(i%17==0?17:0))},
     {"time",Now-i*20000},{"entry",i<34?"BE":"DE"},{"country","NL"},{"relay",i<34?"BRU-001":"FRA-002"},{"exit","nl-ams-wg-006"}}).ToList();
  }
#endif
  WeekCard();
  if(data.Count==0){
   Empty(content,"\uE81C","No route history yet","Keep Stream Deck or the app open while connected. The monitor samples your route every 20 seconds.");
   Btn(Line(content),"Back to overview",()=>Open(0));return;
  }
  var box=Box(content);
  Text(box,"Tunnel latency",17,White,true);
  Gap(box,15);
  var points=data.Take(60).Where(x=>Val(x,"ms")!=null).Select(x=>Num(x,"ms")).ToArray();
  var metrics=Columns(box,3);
  Metric(metrics,"\uE9D9","Average").Text=points.Length==0?"—":Math.Round(points.Average())+" ms";
  Metric(metrics,"\uE74B","Lowest").Text=points.Length==0?"—":points.Min()+" ms";
  Metric(metrics,"\uE74A","Highest").Text=points.Length==0?"—":points.Max()+" ms";Gap(box,10);
  Hint(box,"Latest 60 samples, collected every 20 seconds. Amber marks a failed check.");
  var chart=Columns(box,60);chart.Gap=0;chart.Height=92;chart.Margin=new Thickness(0,14,0,8);
  double max=Math.Max(50,data.Take(60).Select(x=>Num(x,"ms")).DefaultIfEmpty().Max());
  foreach(var x in data.Take(60).Reverse()){
   long ms=Num(x,"ms");
   Add(chart,new Border{VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(1,0,1,0),Background=B(ms>0?Accent:Amber),
    CornerRadius=new CornerRadius(2),Height=ms>0?Math.Max(4,90*ms/max):6,ToolTip=S(x,"relay")+" → "+S(x,"exit")+" · "+Ms(x,"ms")});
  }

  var axis=Add(box,new DockPanel());
  var latest=Mono(axis,"Latest",Muted,12);DockPanel.SetDock(latest,Dock.Right);
  Mono(axis,Stamp(data[Math.Min(data.Count,60)-1],"time"),Muted,12);
  HourCard();
  var table=Box(content);
  Text(table,"Route reliability",17,White,true);Hint(table,"Up to 720 samples on this PC. Failed counts checks that got no answer.");Gap(table);
  Header(table,new[]{"Countries","Relay → exit","Average","Samples","Failed"});
  foreach(var group in data.GroupBy(x=>S(x,"relay")+" → "+S(x,"exit"))){
   var x=group.First();var ok=group.Where(z=>Val(z,"ms")!=null).ToList();
   Header(table,new[]{S(x,"entry")+" → "+S(x,"country"),group.Key,ok.Count>0?Math.Round(ok.Average(z=>Num(z,"ms")))+" ms":"—",group.Count().ToString(),(group.Count()-ok.Count).ToString()},false);
  }
  Gap(table,14);
  Btn(Line(table),"Clear route data",()=>{if(Ask("Clear all route data? This removes route samples, benchmark results, daily summaries and exit times. It cannot be undone.","Clear data",true)){foreach(var k in new[]{"RouteSamples","Benchmarks","Days","ExitHours"})Save(k,new object[0]);File.Delete(F("routes.ndjson"));Open(4);}});
 }
}
