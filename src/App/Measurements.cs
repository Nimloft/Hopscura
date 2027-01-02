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
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

// The speed tests on Tests (measurements are called benchmarks where they are stored) and route history.
partial class Desktop {
 const int SpeedShown=5;
 void SpeedTest(){Send(new Map{{"action","speed"}});}
 // Round, so its half is easy to read too.
 static double ScaleTop(double most){foreach(int x in new[]{50,100,150,200,300,400,500})if(most<=x)return x;return Math.Ceiling(most/500)*500;}
 // One check every 20 seconds. With gaps, for example after a night, minutes would be wrong.
 static string HistoryTitle(int checks,long oldest,long now){
  int minutes=Math.Max(1,(int)Math.Round(checks/3.0));
  return (now-oldest)/60000.0>minutes+5?"Latency in the latest "+(checks==1?"check":checks+" checks"):"Latency in the last "+(minutes==1?"minute":minutes+" minutes");
 }
 // ---- Connecting to an exit that was measured
 readonly List<KeyValuePair<string,Button>> speedGo=new List<KeyValuePair<string,Button>>();Dictionary<string,string> exitIds;
 // Measurements before 1.7.0 have only the server's name. The saved list knows its ID.
 string ExitId(Map x){
  string id=S(x,"id"),server=S(x,"exit");
  if(id=="" && server==S(state,"server"))id=S(state,"exit");
  if(id==""){
   if(exitIds==null){
    exitIds=new Dictionary<string,string>();
    try{foreach(var row in Val(Parse(File.ReadAllText(Path.Combine(dir,"catalog","exits.json"))),"exits") as System.Collections.IEnumerable??new object[0])exitIds[S((Map)row,"provider_id")]=S((Map)row,"id");}
    catch(IOException){}catch(UnauthorizedAccessException){}
   }
   exitIds.TryGetValue(server,out id);
  }
  return Regex.IsMatch(id??"","^[a-z0-9][a-z0-9-]{2,63}$")?id:"";
 }
 void UpdateSpeedGo(){
  string now=S(state,"state")=="connected"?S(state,"server"):"";
  // The newest one with both servers of the route in use. Others with the same exit have nothing to press: you are on it already.
  var mine=now==""?null:speedGo.Select(g=>g.Value).FirstOrDefault(b=>S(b.DataContext as Map,"exit")==now && S(b.DataContext as Map,"relay")==S(state,"relay"));
  foreach(var go in speedGo){go.Value.Visibility=go.Key==now?Visibility.Collapsed:Visibility.Visible;((Border)go.Value.Tag).Visibility=go.Value==mine?Visibility.Visible:Visibility.Collapsed;go.Value.IsEnabled=!busy && (ready || preview);}
 }
 List<Map> Measured(){
  var rows=Rows(Value("Benchmarks"));
  // Versions before 1.6.0 saved what was not measured as {}.
  foreach(var x in rows)foreach(var k in x.Keys.Where(k=>x[k] is Map).ToArray())x.Remove(k);
#if PREVIEW
  if(preview && S(state,"server")!="")rows=Enumerable.Range(0,5).Select(i=>new Map{{"time",Now-i*(i<2?9000000L:70000000L)},{"relay",i%2==0?"BRU-001":"PAR-002"},{"exit",new[]{"nl-ams-wg-006","be-bru-wg-101","de-fra-wg-402","nl-ams-wg-006","ie-dub-wg-101"}[i]},{"ms",31+i*4},{"jitter",1.2+i*.4},{"failed",0},{"attempts",5},{"down",i==4?null:(object)(412-i*57)},{"up",i==4?null:(object)(96-i*9)}}).ToList();
#endif
  return rows;
 }
 void SpeedCard(){
  var one=Box(content);var head=Add(one,new DockPanel());
  runSpeed=Btn(Line(head),"Test speed",SpeedTest);runSpeed.Margin=new Thickness(0);DockPanel.SetDock((UIElement)runSpeed.Parent,Dock.Right);
  var speeds=Line(head);DockPanel.SetDock(speeds,Dock.Right);speeds.VerticalAlignment=VerticalAlignment.Center;
  var about=Add(head,new StackPanel{VerticalAlignment=VerticalAlignment.Center});Text(about,"Speed of this exit",17,White,true);
  Hint(about,"Uses about 35 MB and Cloudflare's speed test servers. It does not reconnect.");
  speedRowsMine=Measured();mineDown=Metric(speeds,"\U000F0040","Download");mineUp=Metric(speeds,"\U000F0554","Upload");mineMs=Metric(speeds,"\U000F0EC4","Latency");ShowSpeed();
  foreach(FrameworkElement m in speeds.Children){m.Margin=new Thickness(18,0,8,0);m.MinWidth=84;}
 }
 void CompareCard(Panel to){
  var b=Box(to);
  Title(b,b,"Compare three routes","It takes five readings on each exit.");
  Hint(b,"Connects to three exits in turn and stays on the best one. Your VPN drops briefly between exits.");
  Gap(b);
  CheckBox withSpeed=null;
  var d=Add(b,new DockPanel());var right=Line(d);DockPanel.SetDock(right,Dock.Right);
  runBenchmark=Btn(right,"Compare routes",()=>{MustBeFree();if(Ask("Compare three routes? This interrupts your connection a few times and can change your exit."+(withSpeed.IsChecked==true?" The speed tests use about 105 MB.":""),"Compare routes"))Connect(LastProfile(),true,false,withSpeed.IsChecked==true);});runBenchmark.Margin=new Thickness(0);
  selected=ProfileChoice(d);
  withSpeed=Check(b,"Also test download and upload, and stay on the fastest download",Value("SpeedCompare")=="1");withSpeed.Margin=new Thickness(0,14,0,0);
  withSpeed.Checked+=(o,e)=>Save("SpeedCompare",1);withSpeed.Unchecked+=(o,e)=>Save("SpeedCompare",0);
  benchmarkStep=Text(b,"",13,Muted);benchmarkStep.Margin=new Thickness(0,8,0,4);
  benchmarkBar=Bar(b,285,out benchmarkFill);benchmarkBar.Visibility=benchmarkStep.Visibility=Visibility.Collapsed;
 }
 // Again after each test, without touching the rest of the page.
 StackPanel measured;
 void FillMeasured(){
  var rows=speedRowsMine=Measured();ShowSpeed();measured.Children.Clear();speedGo.Clear();if(rows.Count==0)return;
  var table=Box(measured);
  Text(table,"Recent measurements",17,White,true);Gap(table,8);
  Action<Grid> room=line=>line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(86)});
  room(Header(table,new[]{"When","Entry → exit","Latency","Jitter","↓ Mbps","↑ Mbps","Failed"}));exitIds=null;
  LoadPlaces();var exits=rows.Take(30).Select(x=>S(x,"exit")).Distinct().ToArray();var entries=rows.Take(30).Select(x=>S(x,"relay")).Distinct().ToArray();
  Action<IEnumerable<Map>> show=some=>{foreach(var x in some){
   var line=Header(table,new[]{Stamp(x,"time"),RouteName(x,exits,entries),Ms(x,"ms"),Val(x,"jitter")==null?"—":Real(x,"jitter").ToString("0.0")+" ms",Rate(x,"down",false),Rate(x,"up",false),S(x,"failed")+"/"+S(x,"attempts")},false);
   ((FrameworkElement)line.Children[1]).ToolTip="Entry server "+S(x,"relay")+"\nExit "+S(x,"exit");
   room(line);foreach(var t in line.Children.OfType<TextBlock>())t.VerticalAlignment=VerticalAlignment.Center;
   string id=ExitId(x);if(id=="")continue;
   var go=Soft(Btn(line,"Connect",()=>ConnectExit(new Map{{"id",id}})),"Connect to "+ExitName(S(x,"exit"),exits));WordOnly(go,true);go.MinHeight=26;go.Padding=new Thickness(9,3,0,4);go.HorizontalAlignment=HorizontalAlignment.Right;Grid.SetColumn(go,7);
   var tag=InUseTag(line,"You are connected through these servers.");line.MinHeight=26;tag.HorizontalAlignment=HorizontalAlignment.Right;tag.VerticalAlignment=VerticalAlignment.Center;Grid.SetColumn(tag,7);go.Tag=tag;go.DataContext=x;
   speedGo.Add(new KeyValuePair<string,Button>(S(x,"exit"),go));}
   UpdateSpeedGo();};
  show(rows.Take(SpeedShown));
  if(rows.Count<=SpeedShown)return;
  var more=Line(measured);more.HorizontalAlignment=HorizontalAlignment.Center;more.Margin=new Thickness(0,0,0,14);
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
 // Without samples there are only the lines of the chart, and what will be on it.
 bool historyEmpty;Grid chartPlot,chartScale;Cells chartBars;const double LeastChart=92,MostChart=240;
 void LatencyCard(){
  latencyBars=null;var box=Box(content);
  historyTitle=Text(box,"",17,White,true);
  Gap(box,15);
  var metrics=Columns(box,3);
  latencyFacts=new[]{Metric(metrics,"\U000F0EC4","Average"),Metric(metrics,"\U000F0040","Lowest"),Metric(metrics,"\U000F0554","Highest")};Gap(box,10);
  Hint(box,"Through the VPN, checked every 20 seconds. Amber marks a failed check.");
  historyOver=Text(box,"",13,Muted);
  // The scale on the left, with a line at its top, its middle and nothing.
  var area=Add(box,new DockPanel{Margin=new Thickness(0,18,0,10)});var scale=Add(area,new Grid{Width=54,Height=LeastChart});DockPanel.SetDock(scale,Dock.Left);
  scaleTop=Text(scale,"",12,Muted);scaleHalf=Text(scale,"",12,Muted);var zero=Text(scale,"0",12,Muted);
  scaleTop.VerticalAlignment=VerticalAlignment.Top;scaleTop.Margin=new Thickness(0,-8,0,0);scaleHalf.VerticalAlignment=VerticalAlignment.Center;zero.VerticalAlignment=VerticalAlignment.Bottom;zero.Margin=new Thickness(0,0,0,-8);
  var plot=Add(area,new Grid{Height=LeastChart});foreach(var at in new[]{VerticalAlignment.Top,VerticalAlignment.Center,VerticalAlignment.Bottom})Add(plot,new Border{Height=1,Background=B("#2A2826"),VerticalAlignment=at});
  var chart=Columns(plot,60);chart.Gap=0;chart.Height=LeastChart;chartPlot=plot;chartScale=scale;chartBars=chart;box.LayoutUpdated+=(o,e)=>FillChart();
  latencyBars=Enumerable.Range(0,60).Select(i=>Add(chart,new Border{VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(1,0,1,0),CornerRadius=new CornerRadius(2)})).ToArray();
  var axis=Add(box,new DockPanel{Margin=new Thickness(54,0,0,0)});
  var latest=Mono(axis,"Latest",Muted,12);DockPanel.SetDock(latest,Dock.Right);
  historyFrom=Mono(axis,"",Muted,12);
 }
 // The chart has the room that the rest of the page leaves.
 void FillChart(){
  if(page!=ActivityPage || historyEmpty || latencyBars==null)return;
  double rest=content.DesiredSize.Height-chartPlot.Height,high=Math.Max(LeastChart,Math.Min(MostChart,Math.Floor(Find<ScrollViewer>("Scroll").Viewport.Height-15-rest)));
  if(rest<=0 || Math.Abs(chartPlot.Height-high)<1)return;
  chartPlot.Height=chartScale.Height=chartBars.Height=high;foreach(var b in latencyBars)BarHeight(b);
 }
 // Its part of the chart is in the tag. A failed check is a low mark.
 void BarHeight(Border bar){if(bar.Tag is double part)bar.Height=part>0?Math.Max(4,chartPlot.Height*part):6;}
 void RouteCards(){
  // Beside each other until one is open, which needs the width.
  var sides=Pair(content,12);var hours=HourCard(sides);var routes=Group(sides,"Route reliability",()=>"Every route, with its failed checks");
  sides.Whole=c=>hours.Shown || routes.Shown;hours.Changed=routes.Changed=()=>sides.InvalidateMeasure();var table=routes.Body;
  Hint(table,"Up to 720 samples on this PC. Failed counts checks that got no answer.");Gap(table);
  Header(table,new[]{"Countries","Entry → exit","Average","Samples","Failed"});
  reachRows=Add(table,new StackPanel());
 }
 void ClearRoutes(){
  if(Ask("Clear all route data? This removes route samples, measurements, daily summaries, exit times and entry server times. It cannot be undone.","Clear data",true)){foreach(var k in new[]{"RouteSamples","Benchmarks","Days","ExitHours","EntryTimings"})Save(k,new object[0]);File.Delete(F("routes.ndjson"));Open(ActivityPage);}
 }
 void UpdateHistory(){
  historyTime=Num(state,"sampleAt");
  string days=Value("Days");if(days!=weekLook){weekLook=days;weekHost.Children.Clear();WeekCard(weekHost);}
  var data=RouteData();
  if((data.Count==0)!=historyEmpty){Open(ActivityPage);return;}
  if(historyEmpty){historyTitle.Text="Latency";historyOver.Text="Nothing measured yet. Keep the app open while connected.";foreach(var f in latencyFacts)f.Text="—";return;}
  string over=S(state,"state")=="connected"?S(state,"transport"):"";historyOver.Text=over==""?"":"Connected over "+(Same(over,"quic")?"QUIC":Same(over,"tcpTls")?"TCP/TLS":over)+(Num(state,"port")>0?", port "+Num(state,"port"):"")+".";historyOver.Visibility=over==""?Visibility.Collapsed:Visibility.Visible;
  var last=data.Take(60).ToList();
  var points=last.Where(x=>Val(x,"ms")!=null).Select(x=>Num(x,"ms")).ToArray();
  latencyFacts[0].Text=points.Length==0?"—":Math.Round(points.Average())+" ms";
  latencyFacts[1].Text=points.Length==0?"—":points.Min()+" ms";
  latencyFacts[2].Text=points.Length==0?"—":points.Max()+" ms";
  double max=ScaleTop(last.Max(x=>Num(x,"ms")));scaleTop.Text=max+" ms";scaleHalf.Text=max/2+"";
  var exits=data.Select(x=>S(x,"exit")).Distinct().ToArray();var entries=data.Select(x=>S(x,"relay")).Distinct().ToArray();
  historyTitle.Text=HistoryTitle(last.Count,Num(last[last.Count-1],"time"),Now);
  for(int i=0;i<60;i++){
   var bar=latencyBars[59-i];bar.Visibility=i<last.Count?Visibility.Visible:Visibility.Hidden;
   if(i>=last.Count)continue;
   var x=last[i];long ms=Num(x,"ms");
   bar.Background=B(ms>0?"#FFF4D9":Amber);bar.Tag=ms>0?ms/max:0.0;BarHeight(bar);bar.ToolTip=RouteName(x,exits,entries)+" · "+(ms>0?Ms(x,"ms"):"Failed")+"\n"+Stamp(x,"time");
  }
  historyFrom.Text=Stamp(last[last.Count-1],"time");
  FillHours();
  var routes=data.GroupBy(x=>S(x,"relay")+" → "+S(x,"exit")).Select(g=>{
   var ok=g.Where(z=>Val(z,"ms")!=null).ToList();
   return new[]{S(g.First(),"entry")+" → "+S(g.First(),"country"),RouteName(g.First(),exits,entries),ok.Count>0?Math.Round(ok.Average(z=>Num(z,"ms")))+" ms":"—",g.Count().ToString(),(g.Count()-ok.Count).ToString(),g.Key};
  }).ToList();
  string look=string.Join("|",routes.Select(r=>r[1]+r[5]));
  if(look!=reachLook){reachLook=look;reachRows.Children.Clear();foreach(var r in routes)((FrameworkElement)Header(reachRows,r.Take(5).ToArray(),false).Children[1]).ToolTip=r[5];return;}
  var lines=reachRows.Children.OfType<Grid>().ToList();
  for(int i=0;i<routes.Count;i++)for(int k=0;k<5;k++){var t=(TextBlock)lines[i].Children[k];t.Text=routes[i][k];t.Foreground=B(t.Text=="—"?Muted:White);}
 }
}
