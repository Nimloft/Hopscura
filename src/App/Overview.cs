using System.Diagnostics;
using System.Reflection;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

// A small line of recent latency. NaN is a check that got no answer, shown as an amber dot at the bottom.
sealed class Spark : Drawn {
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
 // Orange is only for the one thing a page is for. Everything else that can be pressed is grey.
 static void OnCard(Button b,bool primary){b.Background=B(primary?"#FF6025":"#303033");b.Foreground=B(primary?"#180E0B":"#F7F6F5");}
 static Button HopButton(Button b,string says){b.MinHeight=34;b.Padding=new Thickness(13,6,13,7);b.FontSize=13;ToolTipService.SetShowOnDisabled(b,true);return Named(b,says);}
 // Smaller, for what is there when wanted.
 static Button Soft(Button b,string says){HopButton(b,says);b.MinHeight=30;b.Padding=new Thickness(11,4,11,5);b.Margin=new Thickness(0,0,8,0);OnCard(b,false);return b;}
 // Only a sign or a word, until pointed at.
 static Button Bare(Button b,string says){HopButton(b,says);b.Padding=new Thickness(9,5,9,6);b.Margin=new Thickness(0);b.Background=Brushes.Transparent;return b;}
 // Obscura has to disconnect to change its first hop. With the kill switch on, nothing gets out in between.
 static bool EntryWarns(Map state,string answer){return answer.Trim('"')!="0" && S(state,"killSwitch")!="on";}
 void NewEntry(){
  if(S(state,"state")!="connected")throw new Exception("Connect first.");
  if(S(policy,"relay")!="")throw new Exception("Your rules always use entry server "+S(policy,"relay")+". Choose another one in the profile.");
  MustBeFree();
  if(EntryWarns(state,Value("EntryWarning"))){
   int answer=Choose("Find a new entry server? This disconnects you for a few seconds and keeps your exit. The kill switch is off, so programs can use your normal connection until the VPN is back.",false,"Continue","Always continue");
   if(answer<0)return;
   if(answer==1)Save("EntryWarning",0);
  }
  Send(new Map{{"action","entry"}});
 }
 static string NewExitTip(string used){return "Connects to an exit you have not used in the last 30 minutes, with "+(used=="" || IsMine(used)?MineTitle:"your profile "+used)+".";}
 void UpdateHops(bool on,bool working,bool setup){
  bool show=!setup && (on || working),free=on && !busy && !setup;string pinned=S(policy,"relay");
  foreach(var b in new[]{newEntry,switchRoute,switchCity}){b.Visibility=show?Visibility.Visible:Visibility.Collapsed;b.IsEnabled=free;}
  newEntry.IsEnabled=free && pinned=="";
  newEntry.ToolTip=pinned!=""?"Your rules always use entry server "+pinned+". Choose another one in the profile."
   :"Keeps your exit and moves to the fastest other entry server. The VPN disconnects for a few seconds.";
  switchRoute.ToolTip=NewExitTip(on?UsedProfile():"");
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
  try{return RouteSamples(F("routes.ndjson"),Value("RouteSamples"));}catch(IOException){return new List<Map>();}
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
  at=now=="connecting" || now=="connected"?steps.Length-1:now=="test"?1:0;
  return steps;
 }
 StackPanel stepLine;string stepLook;
 void ShowSteps(bool working){
  int at=0;string[] steps=null;
  if(working && !cancelling && !disconnecting && !Yes(Stage(),"back") && lastAction!="connectExit" && lastAction!="disconnect")steps=JobSteps(Stage(),testing,out at);
  string look=steps==null?"":string.Join("|",steps)+at;
  stepLine.Visibility=steps==null?Visibility.Collapsed:Visibility.Visible;
  if(look==stepLook)return;
  stepLook=look;stepLine.Children.Clear();
  if(steps==null)return;
  for(int i=0;i<steps.Length;i++){
   if(i>0)Icon(stepLine,"\U000F0154","#8E8A8C",9).Margin=new Thickness(9,1,9,0);
   if(i<at)Icon(stepLine,"\U000F0144",Good,11).Margin=new Thickness(0,1,5,0);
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
  try{watcher=new FileSystemWatcher(dir){NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.FileName};watcher.Changed+=changed;watcher.Created+=changed;watcher.Renamed+=(o,e)=>changed(o,e);watcher.EnableRaisingEvents=true;}
  catch(Exception){watcher=null;}                        // The timer still looks every second.
 }
 // In the tray with nothing going on, a look every three seconds is enough. A change still wakes it.
 bool Resting(){
  if(watcher==null || Seen || busy || waiting || startUntil!=0 || (mini!=null && mini.IsVisible)){skipped=0;return false;}
  skipped=(skipped+1)%3;return skipped!=0;
 }

 // ---- The page itself
 // On the banner, which looks the same in both themes. Orange is for the button that needs pressing.
 static void OnBanner(Button b,bool primary){b.Background=B(primary?"#FF6025":"#3A3638");b.Foreground=B(primary?"#180E0B":White);}
 TextBlock Chip(Panel p,string glyph,string name,int target,out Button chip){
  var line=new StackPanel{Orientation=Orientation.Horizontal};
  Icon(line,glyph,"#D6CDCA",13).Margin=new Thickness(0,1,7,0);
  if(name!="")Text(line,name,13,"#D6CDCA").Margin=new Thickness(0,0,5,0);
  var value=Text(line,"",13,White,true);value.TextWrapping=TextWrapping.NoWrap;value.TextTrimming=TextTrimming.CharacterEllipsis;value.MaxWidth=130;
  Icon(line,"\U000F0154","#D6CDCA",9).Margin=new Thickness(8,1,0,0);                       // It opens a page.
  chip=Btn(p,"",()=>Open(target));chip.Content=line;chip.Background=B("#CC191719");chip.MinHeight=28;chip.Padding=new Thickness(10,4,11,5);chip.Margin=new Thickness(0,0,8,0);
  var it=chip;it.MouseEnter+=(o,e)=>it.Background=B("#3A3638");it.MouseLeave+=(o,e)=>it.Background=B("#CC191719");
  return value;
 }
 Button killOn;
 void Overview(){
  var hero=Add(content,new Grid{Height=128,Background=B("#201F21"),Margin=new Thickness(0,0,0,16)});
  hero.SizeChanged+=(o,e)=>{hero.Clip=new RectangleGeometry(new Rect(0,0,hero.ActualWidth,hero.ActualHeight),14,14);};
  var skyline=Add(hero,new Skyline{IsHitTestVisible=false});
  RenderOptions.SetEdgeMode(skyline,EdgeMode.Aliased);
  hareRun=Add(hero,new HareRun{IsHitTestVisible=false,Margin=new Thickness(350,0,176,0)});
  RenderOptions.SetEdgeMode(hareRun,EdgeMode.Aliased);
  var summary=Add(hero,new StackPanel{Margin=new Thickness(24,0,0,0),VerticalAlignment=VerticalAlignment.Center,Width=440,HorizontalAlignment=HorizontalAlignment.Left});
  link=Text(summary,"",26,White,true);
  connectionDetail=Text(summary,"",14,"#D6CDCA");connectionDetail.Margin=new Thickness(0,2,0,0);
  connectionDetail.TextWrapping=TextWrapping.NoWrap;connectionDetail.TextTrimming=TextTrimming.CharacterEllipsis;
  progress=Bar(summary,285,out progressFill);progress.HorizontalAlignment=HorizontalAlignment.Left;progress.Margin=new Thickness(0,10,0,8);
  stepLine=Line(summary);stepLook=null;
  chips=Line(summary);chips.Margin=new Thickness(0,9,0,0);Button killChip;
  dnsStatus=Chip(chips,"\U000F0254","",DnsPage,out dnsChip);
  killStatus=Chip(chips,"\U000F10E0","Kill switch",5,out killChip);
  Named(dnsChip,"DNS settings");Named(killChip,"Kill switch settings");killChip.ToolTip="Open the kill switch settings";
  // Where the tip below does not already offer it.
  killOn=Named(Btn(chips,"Turn on",()=>KillOn(KeepLan)),"Turn on the kill switch");killOn.Background=B("#3A3638");killOn.FontSize=13;killOn.MinHeight=28;killOn.Padding=new Thickness(10,4,11,5);killOn.Margin=new Thickness(0);
  killOn.ToolTip="If the VPN drops, programs use your normal connection. The kill switch blocks the internet until the VPN is back.";
  toggle=Btn(hero,"Connect",ToggleVpn,true);toggle.MinWidth=132;toggle.HorizontalAlignment=HorizontalAlignment.Right;toggle.Margin=new Thickness(0,0,24,0);
  var held=Box(content,"#3A2A17");killCard=(Border)held.Parent;
  var heldRow=Add(held,new DockPanel());
  var heldButtons=Line(heldRow);DockPanel.SetDock(heldButtons,Dock.Right);
  Btn(heldButtons,(Os.Win?"Turn off kill switch":"Disconnect"),KillOff).Margin=new Thickness(12,0,0,0);
  var heldText=Add(heldRow,new StackPanel());
  Text(heldText,"The kill switch is blocking the internet",16,White,true);
  Text(heldText,"The VPN is down. Obscura keeps trying to reconnect. "+(Os.Win?"If it cannot, turn the kill switch off.":"If it cannot, disconnect to use your normal connection."),13,"#E8D9C4").Margin=new Thickness(0,3,0,0);
  var ask=Box(content,"#302320");offerCard=(Border)ask.Parent;
  var askRow=Add(ask,new DockPanel());
  var askButtons=Line(askRow);DockPanel.SetDock(askButtons,Dock.Right);
  Btn(askButtons,"Switch",()=>Answer(true),true);Btn(askButtons,"Not now",()=>Answer(false)).Margin=new Thickness(0);
  offerText=Text(askRow,"",15,White,true);
  var port=Box(content,"#302320");portCard=(Border)port.Parent;
  var portRow=Add(port,new DockPanel());
  var portButtons=Line(portRow);DockPanel.SetDock(portButtons,Dock.Right);
  Soft(Btn(portButtons,"Reconnect",()=>{portHidden="";Reconnect();}),"Reconnect to get another port");
  var hidePort=Bare(Btn(portButtons,"",()=>{portHidden=PortPlace;UpdateOverview();}),"Hide the port 53 notice");hidePort.Content=Glyph("\U000F01C0");hidePort.ToolTip="Hide";
  portCard.Padding=new Thickness(24,7,12,8);
  var portText=Text(portRow,"Obscura is using port 53, which some networks slow down or inspect.",13,"#E8D9C4");portText.VerticalAlignment=VerticalAlignment.Center;
  portText.ToolTip="That port is meant for DNS. Obscura chooses the port when it connects. Reconnecting may pick another one.";
  var tip=Box(content);killTip=(Border)tip.Parent;
  var tipRow=Add(tip,new DockPanel());
  var tipButtons=Line(tipRow);DockPanel.SetDock(tipButtons,Dock.Right);
  killTip.Padding=new Thickness(24,7,12,8);
  Soft(Btn(tipButtons,"Turn on",()=>KillOn(KeepLan)),"Turn on the kill switch").ToolTip="Blocks the internet until the VPN is back. It also stops connections Hopscura cannot move into the VPN, such as a call that was already open.";
  var hide=Bare(Btn(tipButtons,"",()=>{Save("KillTip","0");UpdateOverview();}),"Hide the kill switch tip");hide.Content=Glyph("\U000F01C0");hide.ToolTip="Hide";
  Text(tipRow,"The kill switch is off, so programs use your normal connection if the VPN drops.",13,Muted).VerticalAlignment=VerticalAlignment.Center;
  HostCard();
  var first=Box(content);
  setupCard=(Border)first.Parent;
  SetupStep(first,"01",(Os.Win?"Approve the helper":"Install the helper"),(Os.Win?"Windows will ask for administrator approval to install the background tasks.":"Run sudo ./install.sh in the Hopscura folder."));
  SetupStep(first,"02","Choose a route","Use My settings below or make a profile. You can do this before the helper is ready.");
  SetupStep(first,"03","Connect","From here, the tray or a terminal.");
  NextCard();
  var top=Box(content);
  routeCard=(Border)top.Parent;
  var path=Add(top,new Grid());
  hopMiddle=new ColumnDefinition{Width=new GridLength(104)};path.ColumnDefinitions.Add(new ColumnDefinition());path.ColumnDefinitions.Add(hopMiddle);path.ColumnDefinitions.Add(new ColumnDefinition());hops=path;path.SizeChanged+=(o,e)=>PlaceMap();
  var a=Add(path,new StackPanel());var b=Add(path,new StackPanel());Grid.SetColumn(b,2);
  var arrow=Add(path,new Grid{Margin=new Thickness(0,0,28,0),VerticalAlignment=VerticalAlignment.Center});Grid.SetColumn(arrow,1);hopArrow=arrow;
  Add(arrow,new Line{StartPoint=new Point(0,0),EndPoint=new Point(72,0),Stroke=B("#A45B40"),StrokeThickness=2,StrokeDashArray=new Avalonia.Collections.AvaloniaList<double>{2,3},VerticalAlignment=VerticalAlignment.Center});
  var point=Add(arrow,new Border{Background=B("#3F2B24"),Width=32,Height=32,CornerRadius=new CornerRadius(16),HorizontalAlignment=HorizontalAlignment.Center});
  var icon=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};point.Child=icon;Icon(icon,"\U000F0054");
  mapSpot=Add(path,new Border{Margin=new Thickness(0,0,24,0),VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed});Grid.SetColumn(mapSpot,1);
  relay=Endpoint(a,"Entry server","Obscura",out relayCode,out relayId);
  exit=Endpoint(b,"Exit server","Mullvad",out exitCode,out exitId);
  relayMore=Text(a,"",13,Muted);exitMore=Text(b,"",13,Muted);
  // Each hop's buttons sit under it.
  var forEntry=Line(a);var forExit=Line(b);forEntry.Margin=forExit.Margin=new Thickness(0,9,0,0);
  newEntry=Soft(Btn(forEntry,"New entry",NewEntry),"Find a new entry");
  switchRoute=Soft(Btn(forExit,"New exit",NewExit),"Find a new exit");
  switchCity=Soft(Btn(forExit,"Same city",SwitchCity),"Another server in the same city");
  relayId.Visibility=exitId.Visibility=Visibility.Collapsed;        // Shown when pointing at the name.
  routeStats=Add(top,new StackPanel());
  Gap(routeStats,12);Add(routeStats,new Border{Height=1,Background=B("#383739")});Gap(routeStats,14);
  // How the connection is doing, in one line.
  var stats=Add(routeStats,new DockPanel{MinHeight=26});
  spark=Add(stats,new Spark{Width=84,Height=26,Margin=new Thickness(8,0,0,0),Visibility=Visibility.Collapsed});DockPanel.SetDock(spark,Dock.Right);sparkRoute=null;Named(spark,"Recent latency");
  var facts=Add(stats,new WrapPanel{VerticalAlignment=VerticalAlignment.Center});
  Func<string,string,StackPanel> fact=(glyph,name)=>{var l=Line(facts);l.Background=Brushes.Transparent;l.Margin=new Thickness(0,0,26,0);Icon(l,glyph,Peach,14).Margin=new Thickness(0,1,8,0);Named(l,name);return l;};
  latencyColumn=fact("\U000F0EC4","Latency");latency=Text(latencyColumn,"—",15,White,true);latencyNote=Text(latencyColumn,"",13,Muted);latencyNote.Margin=new Thickness(9,1,0,0);
  var carrier=fact("\U000F10E0","Transport");transport=Text(carrier,"—",13,Muted,true);portNote=Text(carrier,"",13,Muted,true);portNote.Margin=new Thickness(9,0,0,0);
  verdict=Text(fact("\U000F04E8","Route check"),"—",13,Muted,true);
  advice=Add(routeStats,new DockPanel{Margin=new Thickness(0,12,0,0)});
  var glance=Add(routeStats,new WrapPanel{Margin=new Thickness(0,8,0,-6)});
  checkText=Glance(glance,"Privacy checks",CheckPage,out checkIcon,()=>{if(checkText.Text==CheckNow && !busy)RunPrivacy();else Open(CheckPage);});rulesText=Glance(glance,"Entry server rules",5,out rulesIcon);
  rulesIcon.Text="\U000F15E0";((FrameworkElement)rulesText.Parent.Parent).ToolTip="Opens the entry server rules, under "+PathOf(5)+".";
  healthReason=Text(advice,"",13,Muted);
  // Two ways to choose the next connection, side by side in one card.
  var pair=Add(Box(content),new Grid());
  foreach(var w in new[]{1.0,0,1.0})pair.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?new GridLength(49):new GridLength(w,GridUnitType.Star)});
  Grid.SetColumn(Add(pair,new Border{Width=1,Background=B("#383739"),HorizontalAlignment=HorizontalAlignment.Center}),1);
  ConnectionCard(Add(pair,new StackPanel()));var saved=Add(pair,new StackPanel());Grid.SetColumn(saved,2);
  var heading=Add(saved,new DockPanel{MinHeight=34});
  addFavourite=Btn(Line(heading),"Add this exit",()=>{
   var rows=Favourites();
   if(rows.Count>=12)throw new Exception("You can keep 12 favourites. Remove one first.");
   if(S(state,"exit")=="" || rows.Any(f=>S(f,"id")==S(state,"exit")))return;
   rows.Add(new Map{{"id",S(state,"exit")},{"server",S(state,"server")},{"city",S(state,"city")},{"country",S(state,"country")}});
   Save("Favourites",rows);removed=null;UpdateFavourites();
  });
  Soft(addFavourite,"Add this exit to favourites").Margin=new Thickness(0);DockPanel.SetDock((UIElement)addFavourite.Parent,Dock.Right);
  Text(heading,"Favourites",17,White,true).VerticalAlignment=VerticalAlignment.Center;
  favouriteList=Add(saved,new StackPanel{Margin=new Thickness(0,2,0,0)});favouriteLook=null;removed=null;
  if(Value("RouteMap")!="0"){
   mapCard=Add(content,new Border{Background=B("#202022"),CornerRadius=new CornerRadius(12),BorderBrush=B("#333335"),BorderThickness=new Thickness(1),Padding=new Thickness(1),Margin=new Thickness(0,0,0,14)});
   map=new RouteMap{Height=172,IsHitTestVisible=false};mapCard.Child=map;RenderOptions.SetEdgeMode(map,EdgeMode.Unspecified);Named(map,"Map of your route");
  }
  UpdateOverview();
 }
 // While disconnected, in the place of the route: what Connect will do, and how it went last time.
 Border nextCard;TextBlock nextText;Cells lastFacts;TextBlock lastRoute,lastMs,lastWhen;bool nextShown;
 void NextCard(){
  var box=Box(content);nextCard=(Border)box.Parent;nextShown=false;
  Text(box,"When you connect",17,White,true);nextText=Text(box,"",14,Muted);nextText.Margin=new Thickness(0,6,0,0);
  lastFacts=Columns(box,3);lastFacts.Margin=new Thickness(0,16,0,0);
  lastRoute=Metric(lastFacts,"\U000F0270","Last route");lastMs=Metric(lastFacts,"\U000F0EC4","Latency then");lastWhen=Metric(lastFacts,"\U000F00C4","Last connected");
  foreach(var t in new[]{lastRoute,lastMs,lastWhen})t.FontSize=15;
 }
 void UpdateNext(bool show){
  nextCard.Visibility=show?Visibility.Visible:Visibility.Collapsed;
  if(show){
   nextText.Text=NextText(ChosenRules());
   if(!nextShown){                                        // The samples are read once each time it appears.
    var last=RouteData().FirstOrDefault(x=>Val(x,"ms")!=null);
    lastFacts.Visibility=last==null?Visibility.Collapsed:Visibility.Visible;
    if(last!=null){
     LoadPlaces();lastRoute.Text=RouteName(last,new string[0]);lastRoute.ToolTip=S(last,"relay")+" → "+S(last,"exit");
     lastMs.Text=Ms(last,"ms");lastWhen.Text=Stamp(last,"time");
    }
   }
  }
  nextShown=show;
 }
 // The cities of a route. The number is there when the list has another exit in the same city.
 string RouteName(Map x,IEnumerable<string> exits,IEnumerable<string> entries=null){return EntryName(S(x,"relay"),entries??new string[0])+" → "+ExitName(S(x,"exit"),exits);}
 string EntryName(string relay,IEnumerable<string> entries){
  string city,other;var from=relayCity.TryGetValue(relay,out city)?PlaceOf(city):null;
  return from==null?relay:from.Name+(entries.Any(e=>e!=relay && relayCity.TryGetValue(e,out other) && other==city)?" "+Regex.Match(relay,"[0-9]*$").Value:"");
 }
 string ExitName(string exit,IEnumerable<string> exits){
  var m=Regex.Match(exit,"^([a-z]{2}-[a-z]{3})-(.*?)([0-9]+)$");var to=m.Success?PlaceOf(m.Groups[1].Value):null;
  return to==null?exit:to.Name+(exits.Any(e=>e!=exit && e.StartsWith(m.Groups[1].Value+"-"))?" "+m.Groups[3].Value:"");
 }
 // The number tells two servers in one city apart.
 static string FavouriteTitle(Map f,List<Map> all){
  var number=Regex.Match(S(f,"server"),"[0-9]+$");
  return S(f,"city")+(number.Success && all.Count(x=>S(x,"city")==S(f,"city") && S(x,"country")==S(f,"country"))>1?"  ·  "+number.Value:"");
 }
 // The favourite removed last can be put back where it was, until this page is left or the list changes again.
 Map removed;int removedAt;
 void RemoveFavourite(Map f){
  var left=Favourites();int at=left.FindIndex(x=>S(x,"id")==S(f,"id"));
  if(at>=0){left.RemoveAt(at);Save("Favourites",left);removed=f;removedAt=at;}
  UpdateFavourites();if(undoRemove!=null)undoRemove.Focus();
 }
 void PutBack(){
  var rows=Favourites();var f=removed;removed=null;
  if(f!=null && rows.Count<12 && !rows.Any(x=>S(x,"id")==S(f,"id"))){rows.Insert(Math.Min(removedAt,rows.Count),f);Save("Favourites",rows);}
  UpdateFavourites();
 }
 Button undoRemove;
 void UndoRow(){
  var line=Item(favouriteList);var right=Line(line);DockPanel.SetDock(right,Dock.Right);
  undoRemove=Soft(Btn(right,"Undo",PutBack),"Put "+S(removed,"server")+" back");undoRemove.Margin=new Thickness(0);
  var says=Text(line,"Removed "+S(removed,"city"),14,Muted);says.VerticalAlignment=VerticalAlignment.Center;says.ToolTip=S(removed,"server");
 }
 void UpdateFavourites(){
  bool on=S(state,"state")=="connected";
  var rows=Favourites();string now=on?S(state,"exit"):"";
  bool known=rows.Any(f=>S(f,"id")==now);
  addFavourite.Content=known?"Added":"Add this exit";addFavourite.IsEnabled=on && now!="" && !known;
  string look=string.Join(",",rows.Select(f=>S(f,"id")))+"|"+now+"|"+busy+ready+"|"+S(removed,"id");
  if(look==favouriteLook)return;                      // Rebuilding every second would drop the keyboard focus.
  favouriteLook=look;favouriteList.Children.Clear();undoRemove=null;
  if(rows.Count==0 && removed!=null){UndoRow();return;}
  if(rows.Count==0){Hint(favouriteList,"Connect to an exit you like, then choose Add this exit to keep it here.");return;}
  foreach(var item in rows){
   if(removed!=null && undoRemove==null && rows.IndexOf(item)==removedAt)UndoRow();
   var f=item;bool here=S(f,"id")==now;
   var line=Item(favouriteList);
   var right=Line(line);DockPanel.SetDock(right,Dock.Right);
   var go=Btn(right,here?"In use":"Connect",()=>ConnectExit(f));go.IsEnabled=!here && !busy && (ready || preview);HopButton(go,"").MinWidth=82;go.Margin=new Thickness(0,0,2,0);
   Named(go,"Connect to "+S(f,"server"));
   var remove=Btn(right,"",()=>RemoveFavourite(f));remove.Content=Glyph("\U000F01C0");remove.Background=Brushes.Transparent;remove.Padding=new Thickness(9,6,9,7);remove.MinHeight=34;remove.Margin=new Thickness(0);
   Named(remove,"Remove "+S(f,"server"));remove.ToolTip="Remove from favourites";
   var words=Add(line,new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)});
   var place=Text(words,FavouriteTitle(f,rows),14,White,true);var under=Add(words,new WrapPanel());                 // The server goes below the country in a small window.
   var land=Text(under,CountryName(S(f,"country")),12,Muted);land.Margin=new Thickness(0,0,9,0);
   words.Background=Brushes.Transparent;words.ToolTip=S(f,"city")+", "+land.Text+"\n"+S(f,"server");
   foreach(var t in new[]{place,land,Mono(under,S(f,"server"),Muted,12)}){t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;}
  }
  if(removed!=null && undoRemove==null)UndoRow();
 }
 // ---- How protected this connection is, and which entry servers it may use. Each opens the page behind it.
 TextBlock checkText,checkIcon,rulesText,rulesIcon;
 TextBlock Glance(Panel p,string says,int target,out TextBlock icon,Action go=null){
  var line=new StackPanel{Orientation=Orientation.Horizontal};
  icon=Icon(line,"",Peach,14);icon.Margin=new Thickness(0,1,8,0);
  var t=Text(line,"",13,White,true);t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;t.MaxWidth=330;
  Icon(line,"\U000F0154",Muted,9).Margin=new Thickness(9,1,0,0);
  var b=Named(Btn(p,"",go??(()=>Open(target))),says);b.Content=line;b.Background=B("#19191B");b.MinHeight=30;b.Padding=new Thickness(11,4,11,5);b.Margin=new Thickness(0,0,8,6);return t;
 }
 // A check says something about this exit and these DNS servers, for a day.
 static bool CheckedHere(Map report,Map state,long now){
  string server=S(state,"server");long age=now-Num(report,"time");
  return server!="" && S(report,"server")==server && S(report,"dns")==S(Val(state,"dns") as Map??new Map(),"provider") && age<86400000 && age>-60000;
 }
 // Text, and ok, look or info.
 const string CheckNow="Not checked on this exit  ·  Check privacy";
 static string[] Glanced(List<Finding> all,bool here){
  int good=all.Count(f=>f.Level=="ok");
  return !here?new[]{CheckNow,"info"}:all.Any(f=>f.Level=="look")?new[]{Verdict(all),"look"}
   :good==all.Count?new[]{"Protected: "+good+" of "+all.Count+" checks","ok"}:new[]{good+" of "+all.Count+" checks passed","info"};
 }
 static string RulesText(Map policy){
  Func<string,string,string> few=(codes,joint)=>{var n=codes.Split(',').Where(c=>c!="").ToArray();return n.Length>2?n.Length+" countries":CountryNames(codes,"").Replace(", ",joint);};
  string only=S(policy,"only"),not=S(policy,"exclude");
  return (S(policy,"relay")!=""?"Entry server "+S(policy,"relay"):only!=""?"Entry in "+few(only," or "):not!=""?"Entry not in "+few(not," or "):"Entry in any country")+(Yes(policy,"strict")?"  ·  Strict mode":"");
 }
 void UpdateGlance(bool on){
  if(!on)return;
  var report=PrivacyReport();var all=Privacy(report);var says=Checking?new[]{"Checking…","info"}:Glanced(all,CheckedHere(report,state,Now));bool look=says[1]=="look",ok=says[1]=="ok";
  checkText.Text=says[0];checkText.Foreground=B(ok?Good:look?Amber:White);
  checkIcon.Text=ok?"\U000F0144":look?"\U000F04E8":"\U000F0288";checkIcon.Foreground=B(ok?Good:look?Amber:Muted);
  ((FrameworkElement)checkText.Parent.Parent).ToolTip=says[0]==CheckNow || Checking?"Shows what sites can see, in about ten seconds. A check counts for one exit and DNS provider, for a day.":"Checked "+Stamp(report,"time")+"\n"+string.Join("\n",all.Select(f=>f.Title));
  rulesText.Text=RulesText(policy);
 }
 // The last check, or while the connection is slow the typical time that the warning is about. The keys do the same.
 static string Latency(Map state){
  string of=S(state,"health")=="slow" && S(state,"reason")!="loss" && Val(state,"recent")!=null?"recent":"ms";
  return Val(state,of)==null?"":Ms(state,of);
 }
 void UpdateHealth(bool on){
  bool warned=on && S(state,"health")=="slow",loss=S(state,"reason")=="loss",known=on && Val(state,"ready")!=null;
  long samples=Num(state,"samples");
  bool learning=known && !Yes(state,"ready"),blind=known && !learning && Val(state,"baseline")==null;
  latencyNote.Text=!known?"":warned?(loss?"Losing checks":"Slower than normal"):learning?"Learning what is normal":blind?"Nothing to compare with":"Normal for this route";
  latencyNote.Foreground=B(warned?Amber:learning || blind?Muted:Good);
  advice.Visibility=warned?Visibility.Visible:Visibility.Collapsed;
  string last=S(state,"probeWindow");
  healthReason.Text=!known?"Connect to measure your normal latency."
   :warned && loss?S(state,"failedProbes")+" of the last "+last+" checks failed. The ones that worked can still look fast."
   :warned?"The last "+last+" checks were typically "+Ms(state,"recent")+", above your "+Ms(state,"limit")+" limit."
   :!Yes(state,"ready")?"Warnings start after 8 checks. "+samples+" so far, one every 20 seconds."
   :Val(state,"baseline")==null?"Too few checks have worked, so there is no normal latency to compare with yet. Only LOSS warnings are active."
   :"The last "+last+" checks were typically "+Ms(state,"recent")+". "+(Num(state,"failedProbes")==0?"None":S(state,"failedProbes"))+" failed.";
  healthReason.Foreground=B(warned?Amber:Muted);
  // The figures behind the verdict, for anyone who wants them.
  latencyColumn.ToolTip=!known?null:blind || learning?healthReason.Text:"Normally "+Ms(state,"baseline")+". Warns above "+Ms(state,"limit")+". "+healthReason.Text;
  // One orange button at a time.
  bool main=warned && offerCard.Visibility!=Visibility.Visible;OnCard(switchRoute,main);
 }
 // Hidden for this network and relay only. It is asked again somewhere else.
 string portHidden="";
 string PortPlace {get{return S(state,"network")+"|"+S(state,"relay");}}
 static bool Port53(Map state,string hidden){return S(state,"state")=="connected" && Num(state,"port")==53 && hidden!=S(state,"network")+"|"+S(state,"relay");}
 static bool TipKill(Map state,string answer){return answer.Trim('"')!="0" && S(state,"state")=="connected" && S(state,"killSwitch")=="off" && S(state,"killError")=="" && S(Val(state,"dns") as Map,"provider")!="network";}
 bool routeShown;
 static bool RouteShown(Map state,bool changing,bool before){string phase=S(state,"state");return phase=="connected" || (before && (changing || phase=="connecting"));}
 void UpdateOverview(){
  string phase=S(state,"state");
  bool on=phase=="connected";
  bool installingNow=!ready && !preview;
  setupCard.Visibility=installingNow && !Outdated?Visibility.Visible:Visibility.Collapsed;
  routeShown=RouteShown(state,busy && !disconnecting,routeShown) && !installingNow;
  routeCard.Visibility=routeShown?Visibility.Visible:Visibility.Collapsed;
  killCard.Visibility=Held && !installingNow?Visibility.Visible:Visibility.Collapsed;
  // Not while the internet is blocked: getting it back comes first.
  offerCard.Visibility=Offer!=null && !Held && !busy && !installingNow?Visibility.Visible:Visibility.Collapsed;
  if(Offer!=null)offerText.Text=OfferText(Offer);
  portCard.Visibility=Port53(state,portHidden) && !busy && !installingNow?Visibility.Visible:Visibility.Collapsed;
  // One question at a time, and not where it cannot be used: with your network's own DNS.
  killTip.Visibility=TipKill(state,Value("KillTip")) && !busy && !installingNow && portCard.Visibility!=Visibility.Visible && offerCard.Visibility!=Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
  hostTip.Visibility=killTip.Visibility!=Visibility.Visible && portCard.Visibility!=Visibility.Visible && offerCard.Visibility!=Visibility.Visible && !busy && !installingNow && TipHost(state,Value("HostTip"),S(ChosenRules(),"hosts"))?Visibility.Visible:Visibility.Collapsed;
  hostText.Text=SameHost(state)+" hosts both your entry server and your exit, so one company could see both ends.";
  killStatus.Text=KillText();bool open1=killStatus.Text=="Off" && S(Dns,"provider")!="network";      // It cannot be used with your network's own DNS.
  killStatus.Foreground=B(Held || S(state,"killError")!="" || open1?Amber:killStatus.Text=="On"?Good:White);
  killOn.Visibility=open1 && Os.Win && ready && !busy && killTip.Visibility!=Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
  link.Text=installingNow?(Outdated?"Update the helper":"Set up Hopscura"):on?"Connected":state.Count==0?"Checking connection":Yes(state,"missing")?"Obscura not found":ServiceOff(state)?"Obscura is not running":phase=="disconnected"?"Disconnected":phase=="disconnecting"?"Disconnecting…":phase=="connecting"?"Connecting…":"Status unavailable";
  // The cities are right below while connected.
  connectionDetail.Text=installingNow?(Outdated?"Windows asks you to approve it. Your settings stay.":"Enable live status and silent VPN controls."):on?"":phase=="disconnected"?"Ready: "+Shown(LastProfile()):Yes(state,"missing")?"Install Obscura VPN and sign in first.":S(state,"text")!=""?S(state,"text"):phase=="connecting"?"Obscura is trying to connect…":phase=="disconnecting"?"":"Waiting for the background monitor…";
  bool working=busy && !installingNow && !Quiet;
  if(working){
   link.Text=cancelling?"Cancelling…":disconnecting?"Disconnecting…":Yes(Stage(),"back")?"Going back…":Yes(Stage(),"entry") || (lastAction=="entry" && Stage().Count<3)?"Changing entry…":S(Stage(),"stage")=="test"?"Testing exits…":S(Stage(),"stage")=="connecting" || S(Stage(),"stage")=="connected"?"Connecting…":Ended?"Stopping…":"Finding an exit…";
   connectionDetail.Text=StageText();
   Glide(progressFill,progress.Width*StageDone(),S(Stage(),"stage")=="connecting");
  }else ResetBar(progressFill);
  connectionDetail.Visibility=connectionDetail.Text==""?Visibility.Collapsed:Visibility.Visible;connectionDetail.ToolTip=connectionDetail.Text;
  progress.Visibility=working?Visibility.Visible:Visibility.Collapsed;ShowSteps(working);
  chips.Visibility=working || installingNow?Visibility.Collapsed:Visibility.Visible;
  relay.Text=on?S(state,"relayCity",S(state,"relay")):phase=="disconnected"?"No entry":"Unavailable";
  exit.Text=on?S(state,"city"):phase=="disconnected"?"No exit":"Unavailable";
  relay.ToolTip=on?relay.Text+"\n"+S(state,"relay")+"\n"+HostedBy(S(state,"relayHost")):null;exit.ToolTip=on?exit.Text+"\n"+S(state,"server")+"\n"+HostedBy(S(state,"exitHost")):null;
  relayMore.Text=on?HostedBy(S(state,"relayHost")):"";exitMore.Text=on?ExitNote(state):"";relayMore.Visibility=exitMore.Visibility=on?Visibility.Visible:Visibility.Collapsed;
  relayCode.Text=on?S(state,"relayCountry","—"):"—";exitCode.Text=on?S(state,"country","—"):"—";
  relayId.Text=S(state,"relay","Entry server");exitId.Text=S(state,"server","Exit server");
  transport.Text=S(state,"transport","—").ToUpperInvariant();
  // Only a port that may cause trouble is worth a line. Any other shows when pointing at the transport.
  string port=on && Num(state,"port")>0?"Port "+Num(state,"port"):"";portNote.Text=Num(state,"port")==53?port:"";portNote.Foreground=B(Amber);
  portNote.Visibility=portNote.Text==""?Visibility.Collapsed:Visibility.Visible;transport.ToolTip=port==""?null:port;
  latency.Text=Latency(state)==""?"—":Latency(state);
  verdict.Text=S(state,"route","—");verdict.Foreground=B(Amber);
  // The route is checked all the time, but only a problem needs a place here.
  bool wrong=on && verdict.Text!="Match" && verdict.Text!="—";
  ((FrameworkElement)verdict.Parent).Visibility=wrong?Visibility.Visible:Visibility.Collapsed;
  routeStats.Visibility=on?Visibility.Visible:Visibility.Collapsed;
  UpdateHealth(on);UpdateSpark(on);UpdateGlance(on);
  networkStatus.Text=S(state,"networkProfile")==""?"":"This network uses the profile "+S(state,"networkProfile")+".";
  networkStatus.Visibility=networkStatus.Text==""?Visibility.Collapsed:Visibility.Visible;
  applyNow.Visibility=on && picked && !busy && !installingNow?Visibility.Visible:Visibility.Collapsed;
  bool taken=offerCard.Visibility==Visibility.Visible || (on && S(state,"health")=="slow");applyNow.Background=B(taken?"#303033":"#FF6025");applyNow.Foreground=B(taken?"#F7F6F5":"#180E0B");
  FoldRoute();
  UpdateNext((phase=="disconnected" || ServiceOff(state)) && !working && !installingNow && !routeShown);
  string dnsLook=S(Dns,"health")=="paused"?"Filter paused":DnsProblem!=""?"Not answering":S(Dns,"name").Split(',')[0];
  dnsStatus.Text=dnsLook;dnsStatus.ToolTip=S(Dns,"name");dnsStatus.Foreground=B(DnsProblem!="" || dnsLook=="Filter paused"?Amber:White);
  dnsChip.Visibility=on && dnsLook!=""?Visibility.Visible:Visibility.Collapsed;
  toggle.Content=installingNow?(Outdated?(installing?"Updating…":"Update helper"):installing?"Setting up…":"Set up helper"):working?"Cancel":VpnActive?"Disconnect":"Connect";
  toggle.IsEnabled=working?Stoppable:!busy && !installing && (installingNow || phase=="disconnected" || ServiceOff(state) || VpnActive);
  OnBanner(toggle,toggle.Content as string!="Disconnect" && toggle.Content as string!="Cancel");
  UpdateHops(on,working,installingNow);
  bool filtered=S(policy,"only")!="" || S(policy,"exclude")!="",pinned=S(policy,"relay")!="";
  filterNote.Text=LastProfile()!=""?"":pinned?"Entry server "+S(policy,"relay")+" is still chosen. Restore the defaults to let Obscura pick.":filtered?"Your entry server countries still apply.":"";
  filterRow.Visibility=filterNote.Text==""?Visibility.Collapsed:Visibility.Visible;
  UpdateFavourites();
  UpdateMap();UpdateHare();
 }
}
