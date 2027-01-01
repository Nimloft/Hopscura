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

// The moving parts of the Overview: buttons for each hop and the steps of a job. Also what wakes the app.
partial class Desktop {
 // ---- One entry server or the other
 // Orange is only for the one thing a page is for. Everything else that can be pressed is grey.
 static void OnCard(Button b,bool primary){b.Background=B(primary?"#FF6025":"#303033");b.Foreground=B(primary?"#180E0B":"#F7F6F5");}
 static Button HopButton(Button b,string says){b.MinHeight=34;b.Padding=new Thickness(13,6,13,7);b.FontSize=13;ToolTipService.SetShowOnDisabled(b,true);return Named(b,says);}
 // Smaller, for what is there when wanted.
 static Button Soft(Button b,string says){HopButton(b,says);b.MinHeight=30;b.Padding=new Thickness(11,4,11,5);b.Margin=new Thickness(0,0,8,0);OnCard(b,false);return b;}
 // Only a sign or a word, until pointed at.
 static Button Bare(Button b,string says){HopButton(b,says);b.Padding=new Thickness(9,5,9,6);b.Margin=new Thickness(0);b.Background=Brushes.Transparent;return b;}
 // Obscura has to disconnect to change its first hop. With the kill switch on, nothing gets out in between.
 static bool EntryWarns(Map state){return S(state,"killSwitch")!="on";}
 void NewEntry(){
  if(S(state,"state")!="connected")throw new Exception("Connect first.");
  if(S(policy,"relay")!="")throw new Exception("Your rules always use entry server "+S(policy,"relay")+". Choose another one in the profile.");
  MustBeFree();
  if(EntryWarns(state) && !Ask("Change entry? This disconnects you for a few seconds and keeps your exit. The kill switch is off, so programs can use your normal connection until the VPN is back.","Continue"))return;
  Send(new Map{{"action","entry"}});
 }
 static string NewExitTip(string used){return "Connects to an exit you have not used in the last 30 minutes, with "+(used=="" || IsMine(used)?MineTitle:"your profile "+used)+".";}
 // Pressing a server opens what can be done with it. While something is going on there is nothing to choose.
 Button cityA,cityB;TextBlock markA,markB;Grid middle;Wire wire;StackPanel route;
 void UpdateHops(bool on,bool setup){
  bool free=!busy && !setup;
  foreach(var b in new[]{cityA,cityB})b.IsHitTestVisible=b.Focusable=free;
  markA.Visibility=markB.Visibility=free?Visibility.Visible:Visibility.Collapsed;
  switchRoute.Visibility=on && !setup?Visibility.Visible:Visibility.Collapsed;switchRoute.IsEnabled=free;switchRoute.ToolTip=NewExitTip(on?UsedProfile():"");
  Named(cityA,"Entry server: "+relay.Text);Named(cityB,"Exit server: "+exit.Text);FitRoute();
 }
 void EntryMenu(){
  if(S(state,"state")!="connected"){PlanMenu(1);return;}
  string pinned=S(policy,"relay");
  Pop(cityA,new[]{"Entry server "+S(state,"relay"),HostedBy(S(state,"relayHost")),pinned!=""?"Your rules always use this one":""},
   new Act(ChangeEntry,NewEntry,"Keeps your exit and moves to the fastest other entry server. The VPN disconnects for a few seconds."){On=pinned==""},
   new Act("Entry server rules",()=>{if(Open(5))Reveal(EntryTitle);},RulesTip(policy)));
 }
 void ExitMenu(){
  if(S(state,"state")!="connected"){PlanMenu(3);return;}
  Pop(cityB,new[]{"Exit server "+S(state,"server"),ExitNote(state)},new Act(ChangeExit,NewExit,NewExitTip(UsedProfile())),
   new Act(OtherServer(),SwitchCity,"Moves to another server in "+S(state,"city","the city you are in")+". The connection drops for a few seconds."),new Act(PlaceTitle+"…",ChoosePlace),
   new Act(NeverDo,()=>NeverUse(ServerHere()),"Moves to another exit, and skips this server from now on."));
 }
 // Before connecting, the profile decides.
 void PlanMenu(int part){
  string name=LastProfile();
  var edit=new Act("Edit "+Shown(name),()=>{if(Open(1))EditProfile(name==""?Mine:name);});
  Pop(part==1?cityA:cityB,new[]{part==1?"Entry server":"Exit server",part==3 && NextExit()!=""?NextExit():Planned(NextRules())[part]},part==1?new[]{edit}:new[]{new Act(PlaceTitle+"…",ChoosePlace,"Connects once, without changing your profile."),edit});
 }
 // Both names in full, beside each other where there is room. Otherwise the line between them goes first.
 void FitRoute(){
  Func<TextBlock,double> wide=x=>{var w=new TextBlock{Text=x.Text,FontFamily=x.FontFamily,FontSize=x.FontSize,FontWeight=x.FontWeight};w.Measure(Size.Infinity);return Math.Ceiling(w.DesiredSize.Width)+1;};
  double room=middle.Bounds.Width,a=wide(relay),b=wide(exit),around=2*14+(relayCode.Visibility==Visibility.Visible?39:0)+(exitCode.Visibility==Visibility.Visible?39:0)+(markA.Visibility==Visibility.Visible?2*17:0);
  if(room<1)return;
  wire.Visibility=room>=a+b+around+58?Visibility.Visible:Visibility.Collapsed;double left=Math.Max(80,room-around-(wire.Visibility==Visibility.Visible?58:4));
  // Still too long, such as with large text: under each other, where each has the whole width.
  bool fits=a+b<=left;route.Orientation=fits?Orientation.Horizontal:Orientation.Vertical;cityA.HorizontalAlignment=cityB.HorizontalAlignment=fits?HorizontalAlignment.Stretch:HorizontalAlignment.Left;cityA.MinHeight=cityB.MinHeight=fits?38:32;cityA.Padding=cityB.Padding=fits?new Thickness(7,6,7,7):new Thickness(7,3,7,4);
  double one=Math.Max(80,room-14-39-17);relay.MaxWidth=fits?a:one;exit.MaxWidth=fits?b:one;
 }
 // The names of the three moves. The tray, search, shortcuts and messages use the same.
 string SetupState {get{return Outdated?"Update helper":"Set up helper";}}
 const string KillOffTitle="Turn off kill switch";
 const string ChangeExit="Change exit",ChangeEntry="Change entry";
 string OtherServer(){return "Other server in "+S(state,"city","the same city");}

 // ---- The samples of the route, newest first
 List<Map> RouteData(){
#if PREVIEW
  if(preview)return Enumerable.Range(0,60).Select(i=>new Map{{"ms",i==14?null:(object)(30+(int)(6*Math.Cos(i*.4))+(i%5)+(i%17==0?17:0))},
    {"time",Now-i*20000},{"entry",i<34?"BE":"DE"},{"country","NL"},{"relay",i<34?"BRU-001":"FRA-002"},{"exit","nl-ams-wg-006"}}).ToList();
#endif
  try{return RouteSamples(F("routes.ndjson"),Value("RouteSamples"));}catch(IOException){return new List<Map>();}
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
 // The figures under the panel, all on one line. Each opens the page behind it.
 TextBlock Tile(string name,Action go,out Grid tile,out StackPanel line){
  tile=Add(tiles,new Grid{Height=StripHeight});
  line=new StackPanel{Orientation=Orientation.Horizontal};Text(line,name,13,Muted).Margin=new Thickness(0,0,7,0);var value=Text(line,"",13,White,true);
  var b=Named(Btn(tile,"",go),name);b.Content=line;b.Background=Brushes.Transparent;b.Padding=new Thickness(7,5,7,6);b.MinHeight=30;b.Margin=new Thickness(0);
  return value;
 }
 const double StripHeight=54,PanelHeight=78;
 static TextBlock Small(TextBlock t){t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;return t;}
 // One that does something says so beside its value, and to a screen reader.
 static void TileSays(Grid tile,string name,string tip){var b=(Button)tile.Children[0];Named(b,name);tile.ToolTip=tip;}
 // The one thing everybody comes for. The words say what pressing it does.
 TextBlock toggleText;PowerSign toggleSign;
 static void Rounded(Button b,double high){
  b.Height=high;b.TemplateApplied+=(o,e)=>{var wash=e.NameScope.Find("wash") as Border;if(wash!=null)foreach(var part in ((Panel)wash.Parent).Children.OfType<Border>())part.CornerRadius=new CornerRadius(high/2);};
  b.FocusAdorner=new Avalonia.Controls.Templates.FuncTemplate<Control>(()=>{var over=new Panel();over.Children.Add(new Border{Margin=new Thickness(-4),CornerRadius=new CornerRadius(high/2+4),BorderBrush=B("#FFB49A"),BorderThickness=new Thickness(2)});return over;});
 }
 void ShowToggle(string says,bool enabled){
  bool go=says!="Disconnect" && says!="Cancel";var ink=B(go?"#180E0B":"#111112");
  toggleText.Text=says;toggleText.Foreground=ink;toggleSign.Show(ink);toggleSign.Visibility=says=="Connect" || says=="Disconnect"?Visibility.Visible:Visibility.Collapsed;Named(toggle,says);
  toggle.Background=B(go?"#FF6025":White);toggle.IsEnabled=enabled;
 }
 // One end of the route.
 TextBlock City(Panel p,Action open,out FlagMark code,out Button b,out TextBlock mark){
  var line=new StackPanel{Orientation=Orientation.Horizontal};
  code=Add(line,new FlagMark(30){VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,1,9,0)});
  var name=Small(Text(line,"",16,White,true));mark=Icon(line,"\U000F014C",Muted,10);mark.Margin=new Thickness(7,2,0,0);
  b=Bare(Btn(p,"",()=>Safe(open)),"");b.Content=line;b.Padding=new Thickness(7,6,7,7);b.MinHeight=38;return name;
 }
 Border hero,jobRow;WrapPanel tiles;StackPanel says;Button killOff;Grid killTile,dnsTile,latencyTile,lastTile,checkTile;TextBlock killAct,jobText;
 // The kill switch can be turned on where it says it is off, unless a tip already asks or it cannot be used.
 bool KillOffered {get{return killAct.Visibility==Visibility.Visible;}}
 void Overview(){
  // On or off, in words, colour and a button that cannot be missed. The route is between them.
  hero=Add(content,new Border{Height=PanelHeight,CornerRadius=new CornerRadius(12),BorderThickness=new Thickness(1),Padding=new Thickness(20,0,15,0)});
  var path=new Grid();hero.Child=path;
  foreach(var w in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto})path.ColumnDefinitions.Add(new ColumnDefinition{Width=w});
  says=Add(path,new StackPanel{VerticalAlignment=VerticalAlignment.Center,MinWidth=120,Margin=new Thickness(0,0,8,2)});
  link=Small(Text(says,"",20,White,true));connectionDetail=Text(says,"",13,"#D6CDCA");connectionDetail.TextTrimming=TextTrimming.CharacterEllipsis;
  middle=Add(path,new Grid());Grid.SetColumn(middle,1);
  route=Add(middle,new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
  relay=City(route,EntryMenu,out relayCode,out cityA,out markA);
  wire=Add(route,new Wire{IsHitTestVisible=false,Width=44,Height=2,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,2,5,0)});
  exit=City(route,ExitMenu,out exitCode,out cityB,out markB);
  middle.SizeChanged+=(o,e)=>FitRoute();
  var act=Add(path,new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)});Grid.SetColumn(act,2);
  // Only while the kill switch blocks the internet.
  killOff=Soft(Btn(act,KillOffTitle,KillOff),KillOffTitle);killOff.Margin=new Thickness(0,0,12,0);
  PauseButton(act);
  toggle=Btn(act,"",ToggleVpn,true);Rounded(toggle,46);toggle.MinWidth=146;toggle.Padding=new Thickness(20,0,20,1);toggle.Margin=new Thickness(0);
  var face=new StackPanel{Orientation=Orientation.Horizontal};toggleSign=Add(face,new PowerSign{Width=19,Height=19,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false,Margin=new Thickness(0,1,9,0)});
  toggleText=Text(face,"",15,White,true);toggle.Content=face;
  // The figures are a line of their own, under the panel. While it works, its steps take their place, so nothing moves.
  tiles=Add(content,new WrapPanel{Margin=new Thickness(14,0,0,0)});StackPanel line;
  tiles.SizeChanged+=(o,e)=>{double gap=tiles.Bounds.Width>720?18:0;foreach(Grid g in tiles.Children)if(g.Margin.Right!=gap)g.Margin=new Thickness(0,0,gap,0);};
  killStatus=Tile("Kill switch",()=>{if(KillOffered)KillOn(KeepLan);else Open(5);},out killTile,out line);killAct=Text(line,"Turn on",13,"#FF946C",true);killAct.Margin=new Thickness(9,0,0,0);
  dnsStatus=Tile("DNS",()=>Open(DnsPage),out dnsTile,out line);
  latency=Tile("Latency",()=>Open(4),out latencyTile,out line);latencyNote=Text(line,"",13,Muted);latencyNote.Margin=new Thickness(7,0,0,0);
  checkText=Tile("Privacy check",()=>{if(checkText.Text==CheckNow && !busy)RunPrivacy();else Open(CheckPage);},out checkTile,out line);
  lastRoute=Tile("Last route",()=>Open(4),out lastTile,out line);lastShown=false;
  jobRow=Add(content,new Border{Height=StripHeight});
  var job=new DockPanel();jobRow.Child=job;
  hareRun=Add(job,new HareRun{IsHitTestVisible=false,Width=240});DockPanel.SetDock(hareRun,Dock.Right);RenderOptions.SetEdgeMode(hareRun,EdgeMode.Aliased);
  var jobWords=Add(job,new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(21,0,10,0)});var says1=Add(jobWords,new DockPanel());
  stepLine=Line(says1);DockPanel.SetDock(stepLine,Dock.Left);stepLine.Margin=new Thickness(0,0,14,0);stepLook=null;jobText=Small(Text(says1,"",13,"#D6CDCA"));
  progress=Bar(jobWords,285,out progressFill);progress.Margin=new Thickness(0,8,0,0);progress.Visibility=Visibility.Visible;
  // Only when something is wrong with the connection.
  var top=Box(content,"#302320");routeCard=(Border)top.Parent;routeCard.Padding=new Thickness(21,8,12,9);
  var topRow1=Add(top,new DockPanel());switchRoute=Soft(Btn(topRow1,ChangeExit,NewExit),ChangeExit);switchRoute.Margin=new Thickness(14,0,0,0);DockPanel.SetDock(switchRoute,Dock.Right);
  var why=Add(topRow1,new StackPanel{VerticalAlignment=VerticalAlignment.Center});verdict=Text(why,"",13,Amber,true);healthReason=Text(why,"",13,Amber);
  var ask=Box(content,"#302320");offerCard=(Border)ask.Parent;
  var askRow=Add(ask,new DockPanel());
  var askButtons=Line(askRow);DockPanel.SetDock(askButtons,Dock.Right);
  Btn(askButtons,"Switch",()=>Answer(true),true);Btn(askButtons,"Not now",()=>Answer(false)).Margin=new Thickness(0);
  offerText=Text(askRow,"",15,White,true);SignCard();
  var port=Box(content,"#302320");portCard=(Border)port.Parent;
  var portRow=Add(port,new DockPanel());
  var portButtons=Line(portRow);DockPanel.SetDock(portButtons,Dock.Right);
  Soft(Btn(portButtons,"Reconnect",()=>{portHidden="";Reconnect();}),"Reconnect to get another port");
  var hidePort=Bare(Btn(portButtons,"",()=>{portHidden=PortPlace;UpdateOverview();}),"Hide the port 53 notice");hidePort.Content=Glyph("\U000F01C0");hidePort.ToolTip="Hide";
  portCard.Padding=new Thickness(21,7,12,8);
  var portText=Text(portRow,"Obscura is using port 53, which some networks slow down or inspect.",13,"#E8D9C4");portText.VerticalAlignment=VerticalAlignment.Center;
  portText.ToolTip="That port is meant for DNS. Obscura chooses the port when it connects. Reconnecting may pick another one.";
  var tip=Box(content);killTip=(Border)tip.Parent;
  var tipRow=Add(tip,new DockPanel());
  var tipButtons=Line(tipRow);DockPanel.SetDock(tipButtons,Dock.Right);
  killTip.Padding=new Thickness(21,7,12,8);
  Soft(Btn(tipButtons,"Turn on",()=>KillOn(KeepLan)),"Turn on the kill switch").ToolTip="Blocks the internet until the VPN is back. It also stops connections Hopscura cannot move into the VPN, such as a call that was already open.";
  var hide=Bare(Btn(tipButtons,"",()=>{Save("KillTip","0");UpdateOverview();}),"Hide the kill switch tip");hide.Content=Glyph("\U000F01C0");hide.ToolTip="Hide";
  Text(tipRow,"The kill switch is off, so programs use your normal connection if the VPN drops.",13,Muted).VerticalAlignment=VerticalAlignment.Center;
  HostCard();
  var first=Box(content);
  setupCard=(Border)first.Parent;setupCard.Margin=new Thickness(0,12,0,14);
  SetupStep(first,"01",(Os.Win?"Approve the helper":"Install the helper"),(Os.Win?"Windows will ask for administrator approval to install the background tasks.":"Run sudo ./install.sh in the Hopscura folder."));
  SetupStep(first,"02","Choose a route","Edit My settings or make a profile, under Profiles. You can do this before the helper is ready.");
  SetupStep(first,"03","Connect","From here, the tray or a terminal.");
  // Where to go: a profile or a favourite, each one press away.
  var where=Add(content,new StackPanel{Margin=new Thickness(0,0,0,14)});
  var pair=Add(where,new Grid());
  foreach(var w in new[]{1.0,0,1.0})pair.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?new GridLength(28):new GridLength(w,GridUnitType.Star)});
  var routes=Add(pair,new StackPanel());var saved=Add(pair,new StackPanel());Grid.SetColumn(saved,2);
  Func<Panel,DockPanel> heading=p=>Add(p,new DockPanel{Height=32,Margin=new Thickness(21,0,8,2)});
  Text(heading(routes),"Profiles",13,Muted,true);
  placeList=Add(routes,new StackPanel());placeLook=null;allPlaces=allFavourites=false;
  var top2=heading(saved);
  addFavourite=Bare(Btn(top2,"Add this exit",AddMenu),"Add this exit to favourites");addFavourite.MinHeight=30;addFavourite.Foreground=B("#FF946C");DockPanel.SetDock(addFavourite,Dock.Right);
  Text(top2,"Favourites",13,Muted,true);
  favouriteList=Add(saved,new StackPanel());favouriteLook=null;removed=null;
  filterRow=Add(where,new DockPanel{Margin=new Thickness(21,14,0,0)});
  var see=Soft(Btn(Line(filterRow),"See rules",()=>{if(Open(5))Reveal(EntryTitle);}),"See the entry server rules");see.Margin=new Thickness(12,0,0,0);DockPanel.SetDock((UIElement)see.Parent,Dock.Right);
  filterNote=Text(filterRow,"",13,Muted);filterNote.VerticalAlignment=VerticalAlignment.Center;
  networkStatus=Text(where,"",13,Muted);networkStatus.Margin=new Thickness(21,12,0,0);
  if(Value("RouteMap")!="0"){
   mapCard=Add(content,new Border{MinHeight=LeastMap,Margin=new Thickness(0,4,0,UnderMap),Background=B("#171719"),CornerRadius=new CornerRadius(8),BorderBrush=B("#262629"),BorderThickness=new Thickness(1),Padding=new Thickness(1)});
   var over=new Grid();mapCard.Child=over;
   map=Add(over,new RouteMap{IsHitTestVisible=false});RenderOptions.SetEdgeMode(map,EdgeMode.Unspecified);Named(map,"Map of your route");
   mapSays=Text(over,"Last route",12,Muted,true);mapSays.HorizontalAlignment=HorizontalAlignment.Left;mapSays.VerticalAlignment=VerticalAlignment.Top;mapSays.Margin=new Thickness(20,13,0,0);mapCard.LayoutUpdated+=(o,e)=>FillMap();
  }
  recent=Add(content,new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(0,0,0,UnderMap)});var top3=heading(recent);
  var line3=Bare(Btn(top3,"Timeline",()=>Open(ActivityPage)),"Open the timeline");line3.MinHeight=30;line3.Foreground=B("#FF946C");DockPanel.SetDock(line3,Dock.Right);
  Text(top3,"Recently",13,Muted,true);recentRows=Add(recent,new StackPanel());
  UpdateOverview();
 }
 // What the window has left under the lists goes to the map, or to the last events where there is no map.
 TextBlock mapSays;static readonly Brush wireOn=B("#4F9A70");const double LeastMap=160,UnderMap=9;
 void FillMap(){
  if(map==null || page!=0 || !mapCard.IsVisible)return;
  double room=Math.Floor(Find<ScrollViewer>("Scroll").Viewport.Height-mapCard.Bounds.Y-UnderMap-((FrameworkElement)content.Parent).Margin.Bottom),high=Math.Max(LeastMap,room);
  if(Math.Abs(mapCard.Height-high)>=1 || double.IsNaN(mapCard.Height))mapCard.Height=high;
 }
 // The last events, from the timeline.
 StackPanel recent,recentRows;DateTime recentFrom;const int FewEvents=5;
 void UpdateRecent(){
  bool show=(ready || preview) && !installing && (map==null || mapCard.Visibility!=Visibility.Visible) && Value("Timeline")!="0";
  if(show){
   DateTime now=DateTime.MinValue;try{now=File.GetLastWriteTimeUtc(EventFile);}catch(IOException){}
   if(now!=recentFrom || recentRows.Tag==null){
    recentFrom=now;recentRows.Tag="read";recentRows.Children.Clear();
    foreach(var e in Events().Where(x=>Tell(x)!=null).Take(FewEvents)){
     var words=Tell(e);var at=DateTimeOffset.FromUnixTimeMilliseconds(Num(e,"t")).LocalDateTime;
     var row=new DockPanel{Height=40,Background=Brushes.Transparent,ToolTip=words[1]+(words[2]==""?"":"\n"+words[2])};
     Add(recentRows,new Border{Child=row,BorderBrush=B("#262629"),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(21,0,15,0)});
     var time=Text(row,at.Date==DateTime.Today?at.ToString("HH:mm"):Stamp(e,"t"),13,Muted);time.Width=98;time.VerticalAlignment=VerticalAlignment.Center;
     Add(row,new Ellipse{Width=8,Height=8,Fill=B(words[0]=="ok"?Good:words[0]=="look"?Amber:"#7C787A"),Margin=new Thickness(0,1,13,0),VerticalAlignment=VerticalAlignment.Center});
     var what=Small(Text(row,words[1],14,White,true));DockPanel.SetDock(what,Dock.Left);
     Small(Text(row,words[2],13,Muted)).Margin=new Thickness(14,1,0,0);
    }
   }
  }
  recent.Visibility=show && recentRows.Children.Count>0?Visibility.Visible:Visibility.Collapsed;
 }
 // While disconnected, the route from last time. The samples are read once each time it appears.
 TextBlock lastRoute;bool lastShown;
 void UpdateLast(bool show){
  if(show && !lastShown){
   var last=RouteData().FirstOrDefault(x=>Val(x,"ms")!=null);lastTile.Tag=last;
   if(last!=null){LoadPlaces();lastRoute.Text=RouteName(last,new string[0]);lastTile.ToolTip=S(last,"relay")+" → "+S(last,"exit")+"\n"+Ms(last,"ms")+", "+Stamp(last,"time");}
  }
  lastShown=show;
 }
 // What the settings ask for: the entry and what limits it, then the exit and the same.
 static string[] Planned(Map p){
  var r=Val(p,"relay") as Map??new Map();string where=S(p,"where"),only=S(r,"only"),not=S(r,"exclude"),id=S(r,"id"),avoid=S(p,"exclude");
  return new[]{id!=""?id:"Fastest",id!=""?"Your choice":where=="Abroad"?"Outside my country":only!=""?"In "+Lands(only,"or"):not!=""?"Not in "+Lands(not,"or"):"In any country",
   "Fastest",where=="Countries" && ExitsOf(p)!=""?"In "+Lands(ExitsOf(p),"or"):where=="Local"?"In my country":where=="Exclude" && avoid!=""?"Not in "+Lands(avoid,"or"):"Outside my country"};
 }
 // On or off, or what is happening. The same words on every page.
 string Headline(bool working){
  string phase=S(state,"state");
  return working?cancelling?"Cancelling…":disconnecting?"Disconnecting…":Yes(Stage(),"back")?"Going back…":Yes(Stage(),"entry") || (lastAction=="entry" && Stage().Count<3)?"Changing entry…":S(Stage(),"stage")=="test"?"Testing exits…":S(Stage(),"stage")=="connecting" || S(Stage(),"stage")=="connected"?"Connecting…":Ended?"Stopping…":"Finding an exit…"
   :Held?"Internet blocked":phase=="connected"?"VPN is on":state.Count==0?"Checking connection":Yes(state,"missing")?"Obscura not found":Paused?"VPN is paused":ServiceOff(state)?"Obscura is not running":phase=="disconnected"?"VPN is off":phase=="disconnecting"?"Disconnecting…":phase=="connecting"?"Connecting…":"Status unavailable";
 }
 // ---- The same button on every other page, in the bar at the bottom
 Border footer;TextBlock barTitle,barText;Button barGo;
 // The tabs and, on Overview, what is going on are beside the title. Every other page has one line for it at the bottom.
 DockPanel topRow,topWords,barWords;Ellipse dot;TextBlock clock;
 void BuildBar(){
  var row=(DockPanel)notice.Parent;footer=(Border)row.Parent;dot=Find<Ellipse>("FooterDot");foreach(var x in new Control[]{notice,Find<Button>("Cancel"),dot})row.Children.Remove(x);
  footer.Padding=new Thickness(32,6,32,6);
  barTitle=new TextBlock{FontSize=15,FontWeight=FontWeights.SemiBold,Foreground=B(White),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,16,0)};
  barGo=new Button{MinWidth=118,MinHeight=38,Padding=new Thickness(16,6,16,7),Margin=new Thickness(18,0,0,0),VerticalAlignment=VerticalAlignment.Center};DockPanel.SetDock(barGo,Dock.Right);
  clock=Glyph(Icons[AutoPage]);clock.FontSize=15;clock.VerticalAlignment=VerticalAlignment.Center;clock.Margin=new Thickness(0,1,8,0);clock.Visibility=Visibility.Collapsed;
  barText=new TextBlock();barGo.Click+=(o,e)=>Safe(()=>{ToggleVpn();UpdateBar();});
  row.MinHeight=38;row.Children.Insert(0,barGo);barWords=Add(row,new DockPanel());
  // The tabs were on a line of their own.
  var title=Find<TextBlock>("TitleText");topRow=(DockPanel)title.Parent;title.FontSize=25;DockPanel.SetDock(title,Dock.Left);((FrameworkElement)topRow.Parent).Margin=new Thickness(32,14,32,12);
  var strip=Find<StackPanel>("Tabs");var old=(Border)((Panel)strip.Parent).Parent;((Panel)strip.Parent).Children.Remove(strip);((Panel)old.Parent).Children.Remove(old);
  Add(topRow,strip);DockPanel.SetDock(strip,Dock.Left);strip.Margin=new Thickness(28,2,0,0);strip.VerticalAlignment=VerticalAlignment.Center;
  topWords=Add(topRow,new DockPanel{HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(28,3,0,0)});
  // Wide windows are used, up to where lines become hard to read.
  topRow.MaxWidth=content.MaxWidth=PageWidth;PlaceNotice();
 }
 const double PageWidth=1560;
 void PlaceNotice(){
  var to=page==0?topWords:barWords;footer.Visibility=page==0?Visibility.Collapsed:Visibility.Visible;
  if(notice.Parent==to)return;
  foreach(var x in new Control[]{dot,clock,barTitle,notice}){if(x.Parent!=null)((Panel)x.Parent).Children.Remove(x);if(x==barTitle && page==0)continue;Add(to,x);if(x!=notice)DockPanel.SetDock(x,Dock.Left);}
  notice.Margin=new Thickness(0);
 }
 // One line, unless it is about something that went wrong.
 void Say(string words,bool all){notice.Text=words;notice.TextWrapping=all?TextWrapping.Wrap:TextWrapping.NoWrap;notice.TextTrimming=TextTrimming.CharacterEllipsis;notice.ToolTip=words==""?null:words;
  // A dot is about the connection now. What is planned gets a clock.
  bool next=page==0 && words!="" && words==NextLine();clock.Visibility=next?Visibility.Visible:Visibility.Collapsed;dot.Visibility=words=="" || next?Visibility.Collapsed:Visibility.Visible;
 }
 void UpdateBar(){
  bool show=page!=0 && page!=WelcomePage && (ready || preview),on=S(state,"state")=="connected",working=busy && !Quiet;
  barTitle.Visibility=barGo.Visibility=show?Visibility.Visible:Visibility.Collapsed;
  footer.Background=B(show && Held && !working?"#3A2A17":show && on && !working?"#1A3A28":"#171719");
  if(!show)return;
  barTitle.Text=Headline(working)+(on && !working && !Held?"  ·  "+S(state,"city"):Paused && !working?"  ·  "+PauseEnds():"");
  string does=busy?"Cancel":VpnActive?"Disconnect":"Connect";bool go=does=="Connect";
  // New words are a new text. One that changes while the button is hidden can keep the width of the old words.
  if(barText.Text!=does)barGo.Content=barText=new TextBlock{Text=does,FontSize=14,FontWeight=FontWeights.SemiBold};
  barText.Foreground=B(go?"#180E0B":"#111112");barGo.Background=B(go?"#FF6025":White);barGo.IsEnabled=busy?Stoppable:!installing && (CanConnect || VpnActive);
  Named(barGo,busy?"Cancel the VPN task":does+" the VPN");
 }
 // ---- The profiles, as places to go
 StackPanel placeList;string placeLook;bool allPlaces,allFavourites;const int FewPlaces=4;
 // A profile that was changed after connecting with it. It offers to reconnect.
 string edited="";
 void Edited(string name){string now=InUse();if(now!="" && Same(now,name))edited=now;}
 // One line for each. The one in use has a green ground.
 const double RowHeight=50;
 static DockPanel Place(Panel p,bool here){
  var line=new DockPanel();Add(p,new Border{Height=RowHeight,Padding=new Thickness(21,0,8,0),CornerRadius=new CornerRadius(here?8:0),Background=here?B("#1A2A20"):Brushes.Transparent,BorderBrush=B("#262629"),BorderThickness=new Thickness(0,0,0,here?0:1),Child=line});return line;
 }
 // Its name in words, and the rest behind it.
 Button Go(Panel p,string says,string named,Action go){var b=Bare(Btn(p,says,go),named);b.Foreground=B("#FF946C");b.IsEnabled=!busy && (ready || preview);return b;}
 static void Here(Panel p,string tip){Add(p,new Border{Child=new TextBlock{Text="In use",FontSize=13,Foreground=B(Good)},Background=Brushes.Transparent,Margin=new Thickness(9,0,9,0),VerticalAlignment=VerticalAlignment.Center,ToolTip=tip});}
 Button Dots(Panel p,string named,IEnumerable<string> about,params Act[] does){
  Button b=null;b=Bare(Btn(p,"",()=>Pop(b,about,does)),named);b.Content=new TextBlock{Text="\u22EF",FontSize=17,Foreground=B(Muted)};b.Padding=new Thickness(9,3,9,5);b.ToolTip="More";return b;
 }
 // What is true, not what can be pressed: green words, the same on every page.
 static Border GreenTag(Panel p,string says,string tip){var tag=Pill(p,says,tip);tag.Margin=tag.Padding=new Thickness(0);tag.Background=Brushes.Transparent;((TextBlock)tag.Child).FontSize=13;((TextBlock)tag.Child).Foreground=B(Good);return tag;}
 static Border InUseTag(Panel p,string tip){return GreenTag(p,"In use",tip);}
 // The rest of a long list, one press away. The keyboard stays on the button.
 void MoreRow(StackPanel list,int count,bool all,Action turn){
  Button more=null;more=Soft(Btn(list,all?"Show fewer":"Show all "+count,()=>{turn();((Button)list.Children[list.Children.Count-1]).Focus();}),"");Named(more,(all?"Show fewer ":"Show all "+count+" ")+(list==placeList?"profiles":"favourites"));
  more.Background=Brushes.Transparent;more.Foreground=B(Muted);more.HorizontalAlignment=HorizontalAlignment.Left;more.Margin=new Thickness(10,6,0,0);
 }
 void UpdatePlaces(){
  string now=InUse(),last=LastProfile();if(now=="" || !Same(now,edited))edited="";
  var names=new[]{Mine}.Concat(Names()).ToArray();Func<string,Map> made=n=>IsMine(n)?MineNow():Profile(n);
  string look=string.Join(",",names.Select(n=>n+Json.Serialize(made(n))))+"|"+now+"|"+last+"|"+edited+"|"+allPlaces+busy+ready+VpnActive;
  if(look==placeLook)return;                          // Rebuilding every second would drop the keyboard focus.
  placeLook=look;placeList.Children.Clear();
  Func<string,bool> here=n=>now!="" && Same(n,now),next=n=>!VpnActive && (IsMine(n)?last=="" || IsMine(last):Same(n,last));
  // The one that matters is always in sight.
  var order=names.OrderByDescending(n=>here(n) || next(n)).ToArray();
  foreach(var item in allPlaces?order:order.Take(FewPlaces)){
   string name=item;var p=made(name);bool changed=here(name) && edited!="";
   var line=Place(placeList,here(name));
   var right=Line(line);DockPanel.SetDock(right,Dock.Right);
   if(here(name) && !changed)Here(right,"You are connected with this profile.");
   else{
    var go=Go(right,changed?"Reconnect":"Connect",(changed?"Reconnect":"Connect")+" with "+Shown(name),()=>{string n=IsMine(name)?Own():name;Remember(n);Connect(n,false,false);});
    if(changed)go.ToolTip="Reconnects with what you changed. The connection drops for a few seconds.";
   }
   Dots(right,"More for "+Shown(name),new[]{RouteLine(p)}.Concat(Traits(p).Select(x=>x.Full)),new Act("Edit",()=>{if(Open(1))EditProfile(name);}));
   string gap=RouteGap(p),warns=gap!=""?gap:changed?"Changed since you connected":"";
   var words=Add(line,new DockPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,1),Background=Brushes.Transparent});
   var called=Small(Text(words,Shown(name),14,White,true));DockPanel.SetDock(called,Dock.Left);called.MaxWidth=warns==""?double.PositiveInfinity:150;
   if(warns!="")Small(Text(words,warns,12,Amber)).Margin=new Thickness(12,1,0,0);
   words.ToolTip=(warns!=""?warns+"\n":"")+RouteLine(p)+string.Concat(Traits(p).Select(x=>"\n"+x.Full))+(next(name)?"\nThe large Connect button uses this.":"");
  }
  if(names.Length>FewPlaces)MoreRow(placeList,names.Length,allPlaces,()=>{allPlaces=!allPlaces;UpdatePlaces();});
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
 // The favourite removed last can be put back where it was, until this page is left or the list changes again.
 Map removed;int removedAt,removedRow;
 void RemoveFavourite(Map f){
  var left=Favourites();int at=left.FindIndex(x=>S(x,"id")==S(f,"id"));
  if(at>=0){removedRow=Math.Max(0,FavouriteOrder(left).FindIndex(x=>S(x,"id")==S(f,"id")));left.RemoveAt(at);Save("Favourites",left);removed=f;removedAt=at;}
  UpdateFavourites();if(undoRemove!=null)undoRemove.Focus();
 }
 void PutBack(){
  var rows=Favourites();var f=removed;removed=null;
  if(f!=null && rows.Count<MostFavourites && !rows.Any(x=>S(x,"id")==S(f,"id"))){rows.Insert(Math.Min(removedAt,rows.Count),f);Save("Favourites",rows);}
  UpdateFavourites();
 }
 Button undoRemove;
 void UndoRow(){
  var line=Place(favouriteList,false);var right=Line(line);DockPanel.SetDock(right,Dock.Right);
  undoRemove=Soft(Btn(right,"Undo",PutBack),"Put "+S(removed,"server",S(removed,"city"))+" back");undoRemove.Margin=new Thickness(0);
  var says=Text(line,"Removed "+S(removed,"name",S(removed,"city")),14,Muted);says.VerticalAlignment=VerticalAlignment.Center;says.ToolTip=FavouriteDetail(removed);
 }
 // The one in use first, then as they were added.
 List<Map> FavouriteOrder(List<Map> rows){return rows.OrderByDescending(f=>FavouriteNow(f,rows)).ToList();}
 void UpdateFavourites(){
  bool on=S(state,"state")=="connected";
  var rows=Favourites();string now=on?S(state,"exit"):"";
  bool known=rows.Any(f=>S(f,"id")==now);
  addFavourite.Visibility=on && now!="" && (!known || (CityNow()!="" && !Kept(CityNow()))) && !(busy && !Quiet)?Visibility.Visible:Visibility.Collapsed;
  string look=string.Join(",",rows.Select(f=>S(f,"id")+"="+S(f,"name")))+"|"+now+"|"+CityNow()+"|"+busy+ready+allFavourites+"|"+S(removed,"id");
  if(look==favouriteLook)return;                      // Rebuilding every second would drop the keyboard focus.
  favouriteLook=look;favouriteList.Children.Clear();undoRemove=null;
  if(rows.Count==0 && removed!=null){UndoRow();return;}
  if(rows.Count==0){Hint(favouriteList,"Connect to an exit you like, then choose Add this exit to keep it or its city here.");return;}
  var order=FavouriteOrder(rows);int row=0;
  foreach(var item in allFavourites?order:order.Take(FewPlaces)){
   if(removed!=null && undoRemove==null && row++==removedRow)UndoRow();
   var f=item;bool here=FavouriteNow(f,rows),city=IsCity(f);string called=city?S(f,"city"):S(f,"server");
   var line=Place(favouriteList,here);string land=CountryName(S(f,"country"));
   var right=Line(line);DockPanel.SetDock(right,Dock.Right);
   if(here)Here(right,city?"You are connected to this city.":"You are connected to this exit.");else Go(right,"Connect","Connect to "+called,()=>ConnectExit(f));
   Dots(right,"More for "+called,new[]{land,FavouriteDetail(f)},new[]{new Act("Rename…",()=>RenameFavourite(f)),new Act("Remove from favourites",()=>RemoveFavourite(f))}.Concat(city?new Act[0]:new[]{new Act(NeverDo,()=>NeverUse(f))}).ToArray());
   Add(line,new FlagMark(27){Text=S(f,"country"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)});
   var place=Small(Text(line,FavouriteTitle(f,rows),14,White,true));place.Margin=new Thickness(0,0,8,1);place.ToolTip=S(f,"city")+", "+land+"\n"+FavouriteDetail(f);
  }
  if(removed!=null && undoRemove==null)UndoRow();
  if(rows.Count>FewPlaces)MoreRow(favouriteList,rows.Count,allFavourites,()=>{allFavourites=!allFavourites;UpdateFavourites();});
 }
 // ---- How protected this connection is, and which entry servers it may use
 TextBlock checkText;
 // A check says something about this exit and these DNS servers, for a day.
 static bool CheckedHere(Map report,Map state,long now){
  string server=S(state,"server");long age=now-Num(report,"time");
  return server!="" && S(report,"server")==server && S(report,"dns")==S(Val(state,"dns") as Map??new Map(),"provider") && age<86400000 && age>-60000;
 }
 // Text, and ok, look or info.
 const string CheckNow="Check now";
 static string[] Glanced(List<Finding> all,bool here){
  int good=all.Count(f=>f.Level=="ok"),look=all.Count(f=>f.Level=="look");
  return !here?new[]{CheckNow,"info"}:look>0?new[]{look+" to look at","look"}:new[]{good+" of "+all.Count+" passed",good==all.Count?"ok":"info"};
 }
 // Short enough for the row. All of it is in the tip.
 static string RulesText(Map policy){
  Func<string,string> few=codes=>{var n=codes.Split(',').Where(c=>c!="").ToArray();return n.Length>1?n.Length+" countries":CountryNames(codes,"");};
  string only=S(policy,"only"),not=S(policy,"exclude");
  return S(policy,"relay")!=""?S(policy,"relay"):only!=""?"In "+few(only):not!=""?"Not in "+few(not):"Any country";
 }
 static string RulesTip(Map policy){
  string only=S(policy,"only"),not=S(policy,"exclude");
  return (S(policy,"relay")!=""?"Always entry server "+S(policy,"relay"):only!=""?"Entry server only in "+Lands(only,"or"):not!=""?"Entry server never in "+Lands(not,"or"):"Entry server in any country")+"."+(Yes(policy,"strict")?" Strict mode is on.":"")+"\nOpens the entry server rules, under "+PathOf(5)+".";
 }
 void UpdateGlance(bool on){
  checkTile.Visibility=on?Visibility.Visible:Visibility.Collapsed;if(!on)return;
  var report=PrivacyReport();var all=Privacy(report);var says=Checking?new[]{"Checking…","info"}:Glanced(all,CheckedHere(report,state,Now));
  checkText.Text=says[0];checkText.Foreground=B(says[1]=="ok"?Good:says[1]=="look"?Amber:White);
  TileSays(checkTile,"Privacy check: "+says[0],says[0]==CheckNow || Checking?"Not checked on this exit. The check shows what sites can see, in about ten seconds. It counts for one exit and DNS provider, for a day.":"Checked "+Stamp(report,"time")+"\n"+string.Join("\n",all.Select(f=>f.Title)));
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
  latencyNote.Text=!known?"":warned?(loss?"Loss":"Slow"):blind?"No baseline yet":"";
  latencyNote.Foreground=B(warned?Amber:Muted);latencyNote.Visibility=latencyNote.Text==""?Visibility.Collapsed:Visibility.Visible;
  healthReason.Visibility=warned?Visibility.Visible:Visibility.Collapsed;
  string last=S(state,"probeWindow");
  healthReason.Text=!known?"Connect to measure your normal latency."
   :warned && loss?S(state,"failedProbes")+" of the last "+last+" checks failed. The ones that worked can still look fast."
   :warned?"The last "+last+" checks were typically "+Ms(state,"recent")+", above your "+Ms(state,"limit")+" limit."
   :!Yes(state,"ready")?"Warnings start after 8 checks. "+samples+" so far, one every 20 seconds."
   :Val(state,"baseline")==null?"Too few checks have worked, so there is no normal latency to compare with yet. Only LOSS warnings are active."
   :"The last "+last+" checks were typically "+Ms(state,"recent")+". "+(Num(state,"failedProbes")==0?"None":S(state,"failedProbes"))+" failed.";
  healthReason.Foreground=B(warned?Amber:Muted);
  // The figures behind the verdict, for anyone who wants them.
  latencyTile.ToolTip=!known?null:blind || learning?healthReason.Text:"Normally "+Ms(state,"baseline")+". Warns above "+Ms(state,"limit")+". "+healthReason.Text;
  // One orange button at a time.
  bool main=warned && offerCard.Visibility!=Visibility.Visible;OnCard(switchRoute,main);
 }
 // Hidden for this network and relay only. It is asked again somewhere else.
 string portHidden="";
 string PortPlace {get{return S(state,"network")+"|"+S(state,"relay");}}
 static bool Port53(Map state,string hidden){return S(state,"state")=="connected" && Num(state,"port")==53 && hidden!=S(state,"network")+"|"+S(state,"relay");}
 static bool TipKill(Map state,string answer){return answer.Trim('"')!="0" && S(state,"state")=="connected" && S(state,"killSwitch")=="off" && S(state,"killError")=="" && S(Val(state,"dns") as Map,"provider")!="network";}
 void UpdateOverview(){
  string phase=S(state,"state");
  bool on=phase=="connected";
  bool installingNow=!ready && !preview;
  setupCard.Visibility=installingNow && !Outdated?Visibility.Visible:Visibility.Collapsed;
  // Not while the internet is blocked: getting it back comes first.
  offerCard.Visibility=Offer!=null && !Held && !busy && !installingNow?Visibility.Visible:Visibility.Collapsed;
  if(Offer!=null)offerText.Text=OfferText(Offer);
  signCard.Visibility=SignIn!="" && offerCard.Visibility!=Visibility.Visible && !busy && !installingNow?Visibility.Visible:Visibility.Collapsed;if(SignIn!="")signText.Text=SignText();
  portCard.Visibility=Port53(state,portHidden) && !busy && !installingNow?Visibility.Visible:Visibility.Collapsed;
  // One question at a time, and not where it cannot be used: with your network's own DNS.
  killTip.Visibility=TipKill(state,Value("KillTip")) && !busy && !installingNow && portCard.Visibility!=Visibility.Visible && offerCard.Visibility!=Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
  hostTip.Visibility=killTip.Visibility!=Visibility.Visible && portCard.Visibility!=Visibility.Visible && offerCard.Visibility!=Visibility.Visible && !busy && !installingNow && TipHost(state,Value("HostTip"),S(RulesOf(UsedProfile()),"hosts"))?Visibility.Visible:Visibility.Collapsed;
  hostText.Text=SameHost(state)+" hosts both your entry server and your exit, so one company could see both ends.";
  bool working=busy && !installingNow && !Quiet;
  killStatus.Text=KillText();bool open1=killStatus.Text=="Off" && S(Dns,"provider")!="network";      // It cannot be used with your network's own DNS.
  killStatus.Foreground=B(Held || S(state,"killError")!="" || open1?Amber:killStatus.Text=="On"?Good:White);
  killAct.Visibility=open1 && Os.Win && ready && !busy && killTip.Visibility!=Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
  TileSays(killTile,KillOffered?"Turn on the kill switch":"Kill switch: "+killStatus.Text,KillOffered?"If the VPN drops, programs use your normal connection. The kill switch blocks the internet until the VPN is back.":"Open the kill switch settings");
  link.Text=installingNow?Outdated?"Helper update needed":"Not set up yet":Headline(working);
  connectionDetail.Text=installingNow?(Outdated?"Windows asks you to approve it. Your settings stay.":"Hopscura needs a helper to see and control the VPN."):working?"":Held?"The kill switch is on and the VPN is down. "+(Os.Win?"Obscura keeps trying to reconnect.":"Disconnect to use your normal connection."):on?InUse()==""?"":Shown(InUse()):Paused?PauseEnds():phase=="disconnected"?"Connects with "+Shown(LastProfile()):Yes(state,"missing")?"Install Obscura VPN and sign in first.":S(state,"text")!=""?S(state,"text"):phase=="connecting"?"Obscura is trying to connect…":phase=="disconnecting"?"":"Waiting for the background monitor…";
  if(working){
   jobText.Text=StageText();
   Glide(progressFill,progress.Width*StageDone(),S(Stage(),"stage")=="connecting");
  }else ResetBar(progressFill);
  connectionDetail.Visibility=connectionDetail.Text==""?Visibility.Collapsed:Visibility.Visible;connectionDetail.ToolTip=connectionDetail.Text+(phase=="disconnected" && !Paused && NextText(ChosenRules())!=""?"\n"+NextText(ChosenRules()):"");
  jobRow.Visibility=working?Visibility.Visible:Visibility.Collapsed;ShowSteps(working);hareRun.Visibility=bunny?Visibility.Visible:Visibility.Collapsed;
  bool lit=on && !working;bool stopped=Held && !installingNow;hero.Background=B(stopped?"#3A2A17":lit?"#1A3A28":"#201F21");hero.BorderBrush=B(lit && !stopped?"#2F6B4A":"#333335");
  // The servers in use. Before connecting, what your settings ask for. While choosing, that, and not the old ones as if they were new.
  bool planned=!on && !Held && !working && (phase=="disconnected" || ServiceOff(state));var plan=planned?Planned(NextRules()):new[]{"—","","—",""};
  bool choosing=working && !disconnecting && !cancelling && !Yes(Stage(),"back") && !Ended,entryOnly=choosing && (Yes(Stage(),"entry") || lastAction=="entry"),found=S(Stage(),"stage")=="connecting";
  string going=found?S(Stage(),"city"):!foreign?goingTo:"";
  bool oldA=on && !choosing,oldB=on && (!choosing || entryOnly);const string choose="Choosing…";
  relay.Text=choosing?choose:on?S(state,"relayCity",S(state,"relay")):plan[0];exit.Text=oldB?S(state,"city"):choosing?(going!=""?going:choose):plan[2];
  if(planned){if(relay.Text=="Fastest")relay.Text="Fastest entry";exit.Text=NextExit()==""?"Fastest exit":NextExit();}
  relay.Foreground=B(choosing?Muted:White);exit.Foreground=B(exit.Text==choose?Muted:White);
  wire.Show(lit?wireOn:B("#5E5D61"));
  bool shown=!stopped && !installingNow && (on || planned || phase=="connecting" || working);route.Visibility=shown?Visibility.Visible:Visibility.Collapsed;killOff.Visibility=stopped && Os.Win?Visibility.Visible:Visibility.Collapsed;
  // Without a route, what is going on has the room.
  Grid.SetColumnSpan(says,shown?1:2);says.MaxWidth=shown?210:double.PositiveInfinity;connectionDetail.TextWrapping=shown?TextWrapping.NoWrap:TextWrapping.Wrap;
  // On the way out, the servers fade with the connection.
  route.Opacity=working && !choosing?.55:1;
  relayCode.Visibility=oldA?Visibility.Visible:Visibility.Collapsed;exitCode.Visibility=oldB?Visibility.Visible:Visibility.Collapsed;
  relay.ToolTip=oldA?relay.Text+"\n"+S(state,"relay")+"\n"+HostedBy(S(state,"relayHost")):null;exit.ToolTip=oldB?exit.Text+"\n"+S(state,"server")+"\n"+HostedBy(S(state,"exitHost")):null;
  relayCode.Text=on?S(state,"relayCountry","—"):"—";exitCode.Text=on?S(state,"country","—"):"—";   // Seen only while they are in use.
  latency.Text=Latency(state)==""?"—":Latency(state);
  UpdateHealth(on);UpdateGlance(on);
  // The route is checked all the time, but only a problem needs a place here.
  string match=S(state,"route");bool wrong=on && match!="" && match!="Match";verdict.Text="Route check: "+match;verdict.Visibility=wrong?Visibility.Visible:Visibility.Collapsed;
  routeCard.Visibility=!installingNow && (wrong || (on && S(state,"health")=="slow"))?Visibility.Visible:Visibility.Collapsed;
  networkStatus.Text=S(state,"networkProfile")==""?"":"This network uses the profile "+S(state,"networkProfile")+".";
  networkStatus.Visibility=networkStatus.Text==""?Visibility.Collapsed:Visibility.Visible;
  UpdateLast(planned && !working && !installingNow);
  string dnsLook=S(Dns,"health")=="paused"?"Filter paused":DnsProblem!=""?"Not answering":S(Dns,"name").Split(',')[0];
  dnsStatus.Text=dnsLook;TileSays(dnsTile,"DNS: "+dnsLook,S(Dns,"name")+"\nOpen the DNS settings");dnsStatus.Foreground=B(DnsProblem!="" || dnsLook=="Filter paused"?Amber:White);
  dnsTile.Visibility=dnsLook!=""?Visibility.Visible:Visibility.Collapsed;latencyTile.Visibility=on?Visibility.Visible:Visibility.Collapsed;
  tiles.Visibility=working || installingNow?Visibility.Collapsed:Visibility.Visible;
  string does=installingNow?(!installing?SetupState:Outdated?"Updating…":"Setting up…"):working?"Cancel":VpnActive?"Disconnect":"Connect";
  ShowToggle(does,working?Stoppable:!busy && !installing && (installingNow || phase=="disconnected" || ServiceOff(state) || VpnActive));
  UpdatePause(on);UpdateHops(on,installingNow);
  bool filtered=S(policy,"only")!="" || S(policy,"exclude")!="",pinned=S(policy,"relay")!="";
  filterNote.Text=LastProfile()!="" || InUse()!=""?"":pinned?"Entry server "+S(policy,"relay")+" is still chosen. Restore the defaults to let Obscura pick.":filtered?"Your entry server countries still apply.":"";
  filterRow.Visibility=filterNote.Text==""?Visibility.Collapsed:Visibility.Visible;
  UpdatePlaces();UpdateFavourites();
  UpdateMap();UpdateRecent();UpdateHare();
  // The map shows it already.
  lastTile.Visibility=lastShown && lastTile.Tag!=null && (map==null || mapCard.Visibility!=Visibility.Visible)?Visibility.Visible:Visibility.Collapsed;
 }
}
