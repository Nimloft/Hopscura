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
 static void OnCard(Button b,bool primary){b.Background=B(primary?"#FF6A33":"#211F1E");b.Foreground=B(primary?"#171310":White);}
 static Button HopButton(Button b,string says){b.MinHeight=36;b.Padding=new Thickness(14,5,14,7);b.FontSize=14;ToolTipService.SetShowOnDisabled(b,true);return Named(b,says);}
 // Smaller, for what is there when wanted.
 static Button Soft(Button b,string says){HopButton(b,says);b.MinHeight=34;b.Padding=new Thickness(13,4,13,6);b.Margin=new Thickness(0,0,8,0);OnCard(b,false);return b;}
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
 Button cityA,cityB;TextBlock markA,markB;FlagMark flagA,flagB;Grid route;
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
 // Both names in full. A long one gets smaller letters.
 void FitRoute(){
  foreach(var (name,b,flag) in new[]{(relay,cityA,flagA),(exit,cityB,flagB)}){
   double room=b.Bounds.Width-b.Padding.Left-b.Padding.Right-30-(flag.IsVisible?33:0);if(room<20)continue;
   var w=new TextBlock{Text=name.Text,FontFamily=Letters,FontSize=20,FontWeight=FontWeights.SemiBold};w.Measure(Size.Infinity);
   name.FontSize=Math.Max(14,Math.Min(20,Math.Floor(20*room/Math.Max(1,w.DesiredSize.Width+1))));
  }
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
   if(i>0)Icon(stepLine,"\U000F0154","#8A847C",9).Margin=new Thickness(9,1,9,0);
   if(i<at)Icon(stepLine,"\U000F0144",Accent,11).Margin=new Thickness(0,1,5,0);
   Text(stepLine,steps[i],13,i==at?White:i<at?"#CFC9C0":Muted,i==at);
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
 internal static readonly bool preview1=true;                               // Pictures are taken at once, so nothing may still be moving.
#else
 internal static readonly bool preview1=false;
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
 // Words with exactly this size, as the large parts of this page need.
 static TextBlock Word(Panel p,string s,double size,string color,bool bold=false){var t=Text(p,s,size,color,bold);t.FontSize=size;return t;}
 // The figures at the bottom, all on one line. Each opens the page behind it.
 TextBlock Tile(string name,Action go,out Grid tile,out StackPanel line){
  tile=Add(tiles,new Grid{Height=StripHeight});
  line=new StackPanel{Orientation=Orientation.Horizontal};Word(line,name,16,Muted).Margin=new Thickness(0,0,7,0);var value=Small(Word(line,"",16,White,true));value.MaxWidth=190;
  var b=Named(Btn(tile,"",go),name);b.Content=line;b.Background=Brushes.Transparent;b.Padding=new Thickness(7,5,7,7);b.MinHeight=36;b.Margin=new Thickness(0);
  return value;
 }
 const double StripHeight=44,PanelHeight=72,KeyHeight=56,Side=36;
 static TextBlock Small(TextBlock t){t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;return t;}
 // One that does something says so beside its value, and to a screen reader.
 static void TileSays(Grid tile,string name,string tip){var b=(Button)tile.Children[0];Named(b,name);tile.ToolTip=tip;}
 // The one thing everybody comes for. The words say what pressing it does.
 TextBlock toggleText;PowerSign toggleSign;
 void ShowToggle(string says,bool enabled){
  bool go=says!="Disconnect" && says!="Cancel";var ink=B(go?"#171310":"#010101");
  toggleText.Text=says;toggleText.Foreground=ink;toggleSign.Show(ink);toggleSign.Visibility=says=="Connect" || says=="Disconnect"?Visibility.Visible:Visibility.Collapsed;Named(toggle,says);
  toggle.Background=B(go?"#FF6A33":White);toggle.IsEnabled=enabled;
 }
 // A large key. Its content says more than words, so it is filled in by the caller.
 Button Deck(Panel p,Action go,CornerRadius corners,double high){
  var b=Btn(p,"",go);b.Classes.Add("deck");b.Height=high;b.Margin=new Thickness(0);b.CornerRadius=corners;b.HorizontalAlignment=HorizontalAlignment.Stretch;return b;
 }
 // One end of the route.
 TextBlock City(Grid p,string end,int column,Action open,CornerRadius corners,out Button b,out TextBlock mark,out FlagMark flag){
  var line=new DockPanel();mark=Icon(line,"\U000F014C",Muted,16);DockPanel.SetDock(mark,Dock.Right);mark.Margin=new Thickness(8,2,0,0);
  var words=Add(line,new StackPanel());Word(words,end,14,Muted);var place=Add(words,new DockPanel());flag=Add(place,new FlagMark(24){Margin=new Thickness(0,1,9,0)});var name=Small(Word(place,"",20,White,true));name.LineHeight=24;
  b=Deck(p,open,corners,PanelHeight);Grid.SetColumn(b,column);b.Content=line;b.Padding=new Thickness(20,0,18,3);b.HorizontalContentAlignment=HorizontalAlignment.Stretch;return name;
 }
 Border jobRow;Grid hero;StackPanel tiles,says;Button killOff;CheckBox killFlip;Grid killTile,dnsTile,latencyTile,lastTile,checkTile,act;TextBlock jobText;
 // The same two columns for the large keys and for the rows under them: 714 and 402 of the usual window.
 static Grid Halves(Panel p){var g=Add(p,new Grid());foreach(var w in new[]{714.0,0,402})g.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?new GridLength(12):new GridLength(w,GridUnitType.Star)});return g;}
 void Overview(){
  // On or off in large letters, over a map of the route.
  mapCard=Add(content,new Border{Height=MapOff,ClipToBounds=true});var over=new Grid();mapCard.Child=over;
  if(Value("RouteMap")!="0"){
   mapCard.MinHeight=LeastMap;mapCard.Height=LeastMap;map=Add(over,new RouteMap{IsHitTestVisible=false});RenderOptions.SetEdgeMode(map,EdgeMode.Aliased);Named(map,"Map of your route");mapCard.LayoutUpdated+=(o,e)=>FillMap();
  }else{hareRun=Add(over,new HareRun{IsHitTestVisible=false,Width=300,Height=90,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,Side,20)});RenderOptions.SetEdgeMode(hareRun,EdgeMode.Aliased);}
  mapSays=Word(over,"Last route",15,Muted);mapSays.HorizontalAlignment=HorizontalAlignment.Right;mapSays.VerticalAlignment=VerticalAlignment.Bottom;mapSays.Margin=new Thickness(0,0,Side,20);mapSays.Visibility=Visibility.Collapsed;
  says=Add(over,new StackPanel{HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom,MaxWidth=760,Margin=new Thickness(Side,0,Side,4)});
  link=Word(says,"",58,"#FFF4D9");Pixel(link);link.LineHeight=68;link.TextWrapping=TextWrapping.NoWrap;
  // While it works, its steps take the place of the line under it, so nothing moves.
  var below=Add(says,new Grid{MinHeight=44});connectionDetail=Word(below,"",20,"#CFC9C0");connectionDetail.VerticalAlignment=VerticalAlignment.Top;
  Action clear=()=>{if(map!=null)map.Keep(new Rect(0,Math.Max(0,mapCard.Bounds.Height-says.Bounds.Height-10),says.Bounds.Width+Side+12,says.Bounds.Height+10));};says.SizeChanged+=(o,e)=>clear();mapCard.SizeChanged+=(o,e)=>clear();
  jobRow=Add(below,new Border{VerticalAlignment=VerticalAlignment.Top});var jobWords=new StackPanel();jobRow.Child=jobWords;var says1=Add(jobWords,new StackPanel{Orientation=Orientation.Horizontal});
  stepLine=Line(says1);stepLine.Margin=new Thickness(0,0,16,0);stepLook=null;jobText=Word(says1,"",15,"#CFC9C0");jobText.TextWrapping=TextWrapping.NoWrap;
  progress=Bar(jobWords,360,out progressFill);progress.Margin=new Thickness(0,10,0,0);progress.Visibility=Visibility.Visible;
  // Only when something is wrong with the connection.
  var top=Box(content,"#241A0E");routeCard=(Border)top.Parent;routeCard.Padding=new Thickness(21,8,12,9);
  var topRow1=Add(top,new DockPanel());switchRoute=Soft(Btn(topRow1,ChangeExit,NewExit),ChangeExit);switchRoute.Margin=new Thickness(14,0,0,0);DockPanel.SetDock(switchRoute,Dock.Right);
  var why=Add(topRow1,new StackPanel{VerticalAlignment=VerticalAlignment.Center});verdict=Text(why,"",13,Amber,true);healthReason=Text(why,"",13,Amber);
  var ask=Box(content,"#241A0E");offerCard=(Border)ask.Parent;
  var askRow=Add(ask,new DockPanel());
  var askButtons=Line(askRow);DockPanel.SetDock(askButtons,Dock.Right);
  Btn(askButtons,"Switch",()=>Answer(true),true);Btn(askButtons,"Not now",()=>Answer(false)).Margin=new Thickness(0);
  offerText=Text(askRow,"",15,White,true);SignCard();
  var port=Box(content,"#241A0E");portCard=(Border)port.Parent;
  var portRow=Add(port,new DockPanel());
  var portButtons=Line(portRow);DockPanel.SetDock(portButtons,Dock.Right);
  Soft(Btn(portButtons,"Reconnect",()=>{portHidden="";Reconnect();}),"Reconnect to get another port");
  var hidePort=Bare(Btn(portButtons,"",()=>{portHidden=PortPlace;UpdateOverview();}),"Hide the port 53 notice");hidePort.Content=Glyph("\U000F01C0");hidePort.ToolTip="Hide";
  portCard.Padding=new Thickness(21,7,12,8);
  var portText=Text(portRow,"Obscura is using port 53, which some networks slow down or inspect.",13,"#CFC9C0");portText.VerticalAlignment=VerticalAlignment.Center;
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
  setupCard=(Border)first.Parent;
  SetupStep(first,"01",(Os.Win?"Approve the helper":"Install the helper"),(Os.Win?"Windows will ask for administrator approval to install the background tasks.":"Run sudo ./install.sh in the Hopscura folder."));
  SetupStep(first,"02","Choose a route","Edit My settings or make a profile, under Profiles. You can do this before the helper is ready.");
  SetupStep(first,"03","Connect","From here, the tray or a terminal.");
  foreach(var c in new[]{routeCard,offerCard,signCard,portCard,killTip,hostTip,setupCard})c.Margin=new Thickness(Side,0,Side,12);
  // The route, and the one thing everybody comes for. The words say what pressing it does.
  hero=Halves(content);hero.Margin=new Thickness(Side,4,Side,0);hero.Height=PanelHeight;
  route=Add(hero,new Grid());foreach(var w in new[]{1.0,0,1})route.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?new GridLength(2):new GridLength(w,GridUnitType.Star)});
  relay=City(route,"Entry",0,EntryMenu,new CornerRadius(14,0,0,14),out cityA,out markA,out flagA);exit=City(route,"Exit",2,ExitMenu,new CornerRadius(0,14,14,0),out cityB,out markB,out flagB);
  route.SizeChanged+=(o,e)=>FitRoute();
  // Only while the kill switch blocks the internet.
  killOff=Named(Deck(hero,KillOff,new CornerRadius(14),PanelHeight),KillOffTitle);killOff.Content=KillOffTitle;killOff.FontSize=18;killOff.Padding=new Thickness(20,0,20,3);
  act=Add(hero,new Grid());foreach(var w in new[]{140.0,0,250})act.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?new GridLength(12):new GridLength(w,GridUnitType.Star)});
  PauseButton(act);
  toggle=Deck(act,ToggleVpn,new CornerRadius(14),PanelHeight);toggle.Padding=new Thickness(8,0,8,4);
  var face=new StackPanel{Orientation=Orientation.Horizontal};toggleSign=Add(face,new PowerSign{Width=24,Height=24,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false,Margin=new Thickness(0,0,11,0)});
  toggleText=Word(face,"",20,White,true);toggle.Content=face;
  // In a narrow window, or with large text, both keep their words whole.
  act.SizeChanged+=(o,e)=>{
   bool tight=act.Bounds.Width<350;toggleText.FontSize=tight?18:20;toggleSign.Width=toggleSign.Height=tight?21:24;toggleSign.Margin=new Thickness(0,0,tight?9:11,0);
   pauseText.FontSize=tight?16:18;pauseBars.Margin=new Thickness(0,1,tight?8:11,0);
  };
  // Where to go: a profile or a favourite, each one press away.
  var where=Add(content,new StackPanel{Margin=new Thickness(Side,20,Side,8)});
  var pair=Halves(where);var routes=Add(pair,new StackPanel());var saved=Add(pair,new StackPanel());Grid.SetColumn(saved,2);
  Func<Panel,DockPanel> heading=p=>Add(p,new DockPanel{Height=34});
  Word(heading(routes),"Profiles",15,Muted);
  placeList=Add(routes,new Cells{Gap=10,Down=10});placeLook=null;allPlaces=allFavourites=false;
  var top2=heading(saved);
  addFavourite=Bare(Btn(top2,"Add this exit",AddMenu),"Add this exit to favourites");addFavourite.MinHeight=30;addFavourite.Foreground=B(Accent);addFavourite.Margin=new Thickness(0,0,-9,0);DockPanel.SetDock(addFavourite,Dock.Right);
  Word(top2,"Favourites",15,Muted);
  favouriteList=Add(saved,new Cells{Gap=10,Down=10});favouriteLook=null;removed=null;
  filterRow=Add(where,new DockPanel{Margin=new Thickness(0,14,0,0)});
  var see=Soft(Btn(Line(filterRow),"See rules",()=>{if(Open(5))Reveal(EntryTitle);}),"See the entry server rules");see.Margin=new Thickness(12,0,0,0);DockPanel.SetDock((UIElement)see.Parent,Dock.Right);
  filterNote=Text(filterRow,"",13,Muted);filterNote.VerticalAlignment=VerticalAlignment.Center;
  networkStatus=Text(where,"",13,Muted);networkStatus.Margin=new Thickness(0,12,0,0);
  recent=Add(content,new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(Side,4,Side,8)});var top3=heading(recent);
  var line3=Bare(Btn(top3,"Timeline",()=>Open(ActivityPage)),"Open the timeline");line3.MinHeight=30;line3.Foreground=B(Accent);line3.Margin=new Thickness(0,0,-9,0);DockPanel.SetDock(line3,Dock.Right);
  Word(top3,"Recently",15,Muted);recentRows=Add(recent,new StackPanel());
  Facts();UpdateOverview();
 }
 // The line at the bottom. The kill switch can be turned on and off there, where the system lets the app do that.
 void Facts(){
  tiles=Find<StackPanel>("Facts");tiles.Children.Clear();StackPanel line;
  killStatus=Tile("Kill switch",()=>Open(5),out killTile,out line);killFlip=null;
  if(Os.Win){
   killTile.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});killTile.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});((TextBlock)line.Children[0]).Margin=new Thickness(0);
   killTile.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
   // The switch is between its name and what it says, as one thing.
   line.Children.Remove(killStatus);killStatus.Margin=new Thickness(9,0,7,2);killStatus.VerticalAlignment=VerticalAlignment.Center;Add(killTile,killStatus);Grid.SetColumn(killStatus,2);
   killFlip=Add(killTile,new CheckBox{Margin=new Thickness(0),VerticalAlignment=VerticalAlignment.Center});Grid.SetColumn(killFlip,1);ToolTipService.SetShowOnDisabled(killFlip,true);
   RoutedEventHandler flip=(o,e)=>{if(killSetting)return;FlipKill(killFlip.IsChecked==true,KeepLan);UpdateOverview();};killFlip.Checked+=flip;killFlip.Unchecked+=flip;
  }
  dnsStatus=Tile("DNS",()=>Open(DnsPage),out dnsTile,out line);
  latency=Tile("Latency",()=>Open(ActivityPage),out latencyTile,out line);latencyNote=Word(line,"",16,Muted);latencyNote.Margin=new Thickness(7,0,0,0);
  checkText=Tile("Privacy check",()=>{if(checkText.Text==CheckNow && !busy)RunPrivacy();else Open(CheckPage);},out checkTile,out line);
  lastRoute=Tile("Last route",()=>Open(ActivityPage),out lastTile,out line);lastShown=false;FitFacts();
 }
 void FitFacts(){
  if(tiles==null)return;double room=((Control)tiles.Parent).Bounds.Width;if(room<1)return;
  double gap=room>900?16:room>800?6:0;tiles.Margin=new Thickness(-7,0,0,0);
  foreach(Grid g in tiles.Children)g.Margin=new Thickness(0,0,gap,0);
  foreach(var t in new[]{killStatus,dnsStatus,latency,checkText,lastRoute})foreach(var x in new[]{t}.Concat(Under(tiles).OfType<TextBlock>().Where(x=>x.Parent is StackPanel)))x.FontSize=room>800?16:15;
 }
 // What the window has left above the keys goes to the map.
 TextBlock mapSays;const double LeastMap=140,MapOff=190;
 void FillMap(){
  if(map==null || page!=0 || !mapCard.IsVisible)return;
  double rest=content.DesiredSize.Height-mapCard.DesiredSize.Height,high=Math.Max(LeastMap,Math.Floor(Find<ScrollViewer>("Scroll").Viewport.Height-rest));
  if(rest>0 && Math.Abs(mapCard.Height-high)>=1)mapCard.Height=high;
 }
 // The last events, from the timeline.
 StackPanel recent,recentRows;DateTime recentFrom;const int FewEvents=5;
 void UpdateRecent(){
  bool show=(ready || preview) && !installing && map==null && Value("Timeline")!="0";
  if(show){
   DateTime now=DateTime.MinValue;try{now=File.GetLastWriteTimeUtc(EventFile);}catch(IOException){}
   if(now!=recentFrom || recentRows.Tag==null){
    recentFrom=now;recentRows.Tag="read";recentRows.Children.Clear();
    foreach(var e in Events().Where(x=>Tell(x)!=null).Take(FewEvents)){
     var words=Tell(e);var at=DateTimeOffset.FromUnixTimeMilliseconds(Num(e,"t")).LocalDateTime;
     var row=new DockPanel{Height=40,Background=Brushes.Transparent,ToolTip=words[1]+(words[2]==""?"":"\n"+words[2])};
     Add(recentRows,new Border{Child=row,BorderBrush=B("#2A2826"),BorderThickness=new Thickness(0,0,0,1)});
     var time=Text(row,at.Date==DateTime.Today?at.ToString("HH:mm"):Stamp(e,"t"),13,Muted);time.Width=98;time.VerticalAlignment=VerticalAlignment.Center;
     Add(row,new Border{Width=20,Height=5,CornerRadius=new CornerRadius(3),Background=B(words[0]=="ok"?"#CFC9C0":words[0]=="look"?Amber:"#45413D"),Margin=new Thickness(0,1,14,0),VerticalAlignment=VerticalAlignment.Center});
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
 // Off, and not for a moment only. The words for it are dimmer than those for a connection.
 bool IsOff {get{return !Held && !Paused && (S(state,"state")=="disconnected" || ServiceOff(state));}}
 string Headline(bool working){
  string phase=S(state,"state");
  return working?cancelling?"Cancelling…":disconnecting?"Disconnecting…":Yes(Stage(),"back")?"Going back…":Yes(Stage(),"entry") || (lastAction=="entry" && Stage().Count<3)?"Changing entry…":S(Stage(),"stage")=="test"?"Testing exits…":S(Stage(),"stage")=="connecting" || S(Stage(),"stage")=="connected"?"Connecting…":Ended?"Stopping…":"Finding an exit…"
   :Held?"Internet blocked":phase=="connected"?"VPN is on":state.Count==0?"Checking connection":Yes(state,"missing")?"Obscura not found":Paused?"VPN is paused":ServiceOff(state)?"Obscura is not running":phase=="disconnected"?"VPN is off":phase=="disconnecting"?"Disconnecting…":phase=="connecting"?"Connecting…":"Status unavailable";
 }
 // ---- The same button on every other page, in the bar at the bottom
 DockPanel footer,bar;TextBlock barTitle,barText;Button barGo,barPause;Border dot,word;
 void BuildBar(){
  footer=Find<DockPanel>("Footer");bar=Find<DockPanel>("Bar");word=Find<Border>("Word");
  notice=new TextBlock{VerticalAlignment=VerticalAlignment.Center};
  dot=new Border{Width=20,Height=5,CornerRadius=new CornerRadius(3),Margin=new Thickness(0,2,14,0),VerticalAlignment=VerticalAlignment.Center};
  barTitle=new TextBlock{FontSize=16,FontWeight=FontWeights.SemiBold,Foreground=B(White),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,18,0)};
  barGo=new Button{MinWidth=128,MinHeight=42,Padding=new Thickness(18,6,18,8),Margin=new Thickness(18,0,0,0),VerticalAlignment=VerticalAlignment.Center};
  barText=new TextBlock();barGo.Click+=(o,e)=>Safe(()=>{ToggleVpn();UpdateBar();});
  barPause=new Button{MinHeight=42,Padding=new Thickness(18,6,18,8),Margin=new Thickness(18,0,-8,0),VerticalAlignment=VerticalAlignment.Center};barPause.Click+=(o,e)=>Safe(()=>PauseMenu(barPause));
  foreach(var x in new Control[]{barGo,barPause,dot,barTitle}){Add(bar,x);DockPanel.SetDock(x,x==barGo || x==barPause?Dock.Right:Dock.Left);}
  ((Control)bar.Parent).SizeChanged+=(o,e)=>FitFacts();PlaceNotice();
 }
 // Wide windows are used, up to where lines become hard to read. Overview has its map, and uses all of it.
 const double PageWidth=1560;
 // On Overview, what just happened lies over the map for a moment. Every other page has one line for it at the bottom.
 void PlaceNotice(){
  Find<StackPanel>("Facts").Visibility=page==0?Visibility.Visible:Visibility.Collapsed;bar.Visibility=page==0?Visibility.Collapsed:Visibility.Visible;
  if(page==0){if(word.Child!=notice){bar.Children.Remove(notice);word.Child=notice;}}
  else if(notice.Parent!=bar){word.Child=null;Add(bar,notice);}
  ShowWord();
 }
 void ShowWord(){word.Visibility=page==0 && !string.IsNullOrEmpty(notice.Text)?Visibility.Visible:Visibility.Collapsed;}
 // One line, unless it is about something that went wrong.
 void Say(string words,bool all){notice.Text=words;notice.TextWrapping=all?TextWrapping.Wrap:TextWrapping.NoWrap;notice.TextTrimming=TextTrimming.CharacterEllipsis;notice.ToolTip=words==""?null:words;dot.Visibility=words==""?Visibility.Collapsed:Visibility.Visible;ShowWord();}
 void UpdateBar(){
  bool show=page!=0 && page!=WelcomePage && (ready || preview),on=S(state,"state")=="connected",working=busy && !Quiet;
  barTitle.Visibility=barGo.Visibility=show?Visibility.Visible:Visibility.Collapsed;
  barPause.Visibility=show && MayPause?Visibility.Visible:Visibility.Collapsed;
  if(!show)return;
  barTitle.Foreground=B(Held && !working?Amber:IsOff && !working?Muted:White);barTitle.Text=Headline(working)+(on && !working && !Held?"  ·  "+S(state,"city"):Paused && !working?"  ·  "+PauseEnds():"");
  string does=busy?"Cancel":VpnActive?"Disconnect":"Connect";bool go=does=="Connect";
  // New words are a new text. One that changes while the button is hidden can keep the width of the old words.
  if(barText.Text!=does)barGo.Content=barText=new TextBlock{Text=does,FontSize=16,FontWeight=FontWeights.SemiBold};
  barText.Foreground=B(go?"#171310":"#010101");barGo.Background=B(go?"#FF6A33":White);barGo.IsEnabled=busy?Stoppable:!installing && (CanConnect || VpnActive);
  Named(barGo,busy?"Cancel the VPN task":does+" the VPN");
  var old=barPause.Content as TextBlock;if(old==null || old.Text!=PauseWord)barPause.Content=new TextBlock{Text=PauseWord,FontSize=16,FontWeight=FontWeights.SemiBold};
  NamePause(barPause);
 }
 // ---- The profiles, as places to go
 Cells placeList;string placeLook;bool allPlaces,allFavourites;const int FewPlaces=4,FewFavourites=2;
 // A profile that was changed after connecting with it. It offers to reconnect.
 string edited="";
 void Edited(string name){string now=InUse();if(now!="" && Same(now,name))edited=now;}
 // A key for each, equally wide. The one in use is pressed in, and its light is on.
 // What else can be done is behind the dots that come over the end of the key, and behind the right mouse button.
 Button Place(Panel p,string name,string under,string named,bool here,bool warns,string tip,Action go,string more,IEnumerable<string> about,string land,params Act[] does){
  var cell=Add(p,new Grid{Height=KeyHeight,Background=Brushes.Transparent});Button dots=null;
  var b=Deck(cell,go??(()=>Pop(dots,about,does)),new CornerRadius(12),KeyHeight);Named(b,named);b.Padding=new Thickness(14,0,12,here?0:3);b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
  b.Background=B(here?"#2C1A12":"#211F1E");b.ToolTip=tip;b.IsEnabled=go==null || (!busy && (ready || preview));ToolTipService.SetShowOnDisabled(b,true);
  var line=new DockPanel();var light=Add(line,new Border{Width=4,Height=24,CornerRadius=new CornerRadius(2),Margin=new Thickness(0,0,11,0),VerticalAlignment=VerticalAlignment.Center,Background=B(!here?"#45413D":warns?Amber:"#FF6A33")});DockPanel.SetDock(light,Dock.Left);
  // A flag takes the place of the light. The colour of the key still says which one is in use.
  if(land.Length==2){light.IsVisible=false;var flag=Add(line,new FlagMark(22){Code=land,Margin=new Thickness(0,0,10,0)});DockPanel.SetDock(flag,Dock.Left);}
  if(here && !warns)light.BoxShadow=BoxShadows.Parse("0 0 12 0 #FF6A33");
  var words=Add(line,new StackPanel{VerticalAlignment=VerticalAlignment.Center});Small(Word(words,name,KeyFont,here?"#FFF4D9":"#DDD7CD",true));if(under!="")Small(Word(words,under,13,warns?Amber:Muted));b.Content=line;
  if(does.Length==0)return b;
  dots=Bare(Btn(cell,"",()=>Pop(dots,about,does)),more);dots.Content=new TextBlock{Text="\u22EF",FontSize=20,Foreground=B(White)};dots.Width=44;dots.MinHeight=44;dots.Padding=new Thickness(0);dots.Margin=new Thickness(0,0,6,here?0:3);dots.HorizontalAlignment=HorizontalAlignment.Right;dots.ToolTip="More";dots.Opacity=0;dots.Background=b.Background;
  Action<bool> show=on=>dots.Opacity=on?1:0;Action look=()=>show(cell.IsPointerOver || (PlainWindow.KeyLast && cell.IsKeyboardFocusWithin));
  cell.PointerEntered+=(o,e)=>show(true);cell.PointerExited+=(o,e)=>look();cell.GotFocus+=(o,e)=>look();cell.LostFocus+=(o,e)=>window.Dispatcher.BeginInvoke(look);
  cell.ContextRequested+=(o,e)=>{e.Handled=true;Safe(()=>Pop(dots,about,does));};
  return b;
 }
 // What is true, not what can be pressed: orange words, the same on every page.
 static Border StateTag(Panel p,string says,string tip){var tag=Pill(p,says,tip);tag.Margin=tag.Padding=new Thickness(0);tag.Background=Brushes.Transparent;((TextBlock)tag.Child).FontSize=14;((TextBlock)tag.Child).Foreground=B(Accent);return tag;}
 static Border InUseTag(Panel p,string tip){return StateTag(p,"In use",tip);}
 // The rest of a long list, one press away. The keyboard stays on the button.
 void MoreKey(Cells list,int count,bool all,Action turn){
  string says=all?"Show fewer":"Show all "+count;
  var b=Deck(list,()=>{turn();((Button)list.Children[list.Children.Count-1]).Focus();},new CornerRadius(12),KeyHeight);Named(b,says+(list==placeList?" profiles":" favourites"));
  b.Padding=new Thickness(12,0,12,3);b.Content=says;b.FontSize=16;b.Foreground=B("#CFC9C0");
 }
 const double KeyFont=16;
 // As many keys in a row as there is room for with every name in full. A few keys share the whole row.
 static void Fit(Cells list,int most,IEnumerable<string> names,double more=0){
  var all=names.ToList();list.Across=Math.Max(2,Math.Min(most,all.Count));
  list.Least=all.Max(n=>{var t=new TextBlock{Text=n,FontFamily=Letters,FontSize=KeyFont,FontWeight=FontWeights.SemiBold};t.Measure(Size.Infinity);return t.DesiredSize.Width;})+44+more;
 }
 void UpdatePlaces(){
  string now=InUse(),last=NextProfile();if(now=="" || !Same(now,edited))edited="";
  var names=new[]{Mine}.Concat(Names()).ToArray();Func<string,Map> made=n=>IsMine(n)?MineNow():Profile(n);const int few=FewPlaces;
  string look=string.Join(",",names.Select(n=>n+Json.Serialize(made(n))))+"|"+now+"|"+(last??"?")+"|"+edited+"|"+allPlaces+busy+ready+VpnActive;
  if(look==placeLook)return;                          // Rebuilding every second would drop the keyboard focus.
  placeLook=look;placeList.Children.Clear();
  Func<string,bool> here=n=>now!="" && Same(n,now),next=n=>!VpnActive && last!=null && (IsMine(n)?last=="" || IsMine(last):Same(n,last));
  // The one that matters is always in sight.
  var order=names.OrderByDescending(n=>here(n) || next(n)).ToArray();bool long1=names.Length>few;var shown=(allPlaces || !long1?order:order.Take(few-1)).ToList();
  Fit(placeList,few,shown.Select(Shown).Concat(long1?new[]{"Show all 99"}:new string[0]));
  foreach(var item in shown){
   string name=item;var p=made(name);bool used=here(name),changed=used && edited!="";string gap=RouteGap(p);
   Action go=()=>{string n=IsMine(name)?Own():name;Remember(n);Connect(n,false,false);};
   string tip=(gap!=""?gap+"\n":changed?"Changed since you connected. Press to reconnect with it. The connection drops for a few seconds.\n":"")+RouteLine(p)+string.Concat(Traits(p).Select(x=>"\n"+x.Full))+(next(name)?"\nThe large Connect button uses this.":"");
   var key=Place(placeList,Shown(name),changed?"Reconnect":gap!=""?"No exit to use":"",changed?"Reconnect with "+Shown(name):used?Shown(name)+", in use":"Connect with "+Shown(name),used,changed || gap!="",tip,used && !changed?null:go,
    "More for "+Shown(name),new[]{used?"You are connected with this profile.":"",RouteLine(p)}.Concat(Traits(p).Select(x=>x.Full)),"",new Act("Edit",()=>{if(Open(1))EditProfile(name);}));
   // The same orange as Connect, around the one it will use.
   if(next(name) && ready && !busy)Add((Panel)key.Parent,new Border{Name="next",BorderBrush=B("#FF6A33"),BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(12),IsHitTestVisible=false});
  }
  if(long1)MoreKey(placeList,names.Length,allPlaces,()=>{allPlaces=!allPlaces;UpdatePlaces();});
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
  undoRemove=Place(favouriteList,"Undo","Removed "+S(removed,"name",S(removed,"city")),"Put "+S(removed,"server",S(removed,"city"))+" back",false,false,FavouriteDetail(removed),PutBack,"",new string[0],"");undoRemove.IsEnabled=true;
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
  favouriteLook=look;favouriteList.Children.Clear();undoRemove=null;favouriteList.Least=0;favouriteList.Across=rows.Count==0 && removed==null?1:FewFavourites;
  if(rows.Count==0 && removed!=null){UndoRow();return;}
  if(rows.Count==0){Hint(favouriteList,on?"Choose Add this exit to keep it or its city here.":"Connect to an exit you like, then add it here.");return;}
  // An undo takes the place of the key that has gone.
  var order=FavouriteOrder(rows);int row=0,keys=rows.Count+(removed!=null?1:0);bool long1=rows.Count>FewFavourites;
  var shown=(allFavourites || !long1?order:order.Take(removed!=null?0:FewFavourites-1)).ToList();
  // Two exits in one city have their server under the name, to tell them apart.
  Func<Map,string> title=f=>S(f,"name")!=""?S(f,"name"):S(f,"city"),which=f=>S(f,"name")=="" && !IsCity(f) && rows.Count(x=>S(x,"name")=="" && S(x,"city")==S(f,"city") && S(x,"country")==S(f,"country"))>1?S(f,"server"):"";
  Fit(favouriteList,FewFavourites,shown.Select(title).Concat(new[]{"Show all 99"}),17);
  foreach(var item in shown){
   if(removed!=null && undoRemove==null && row++==removedRow)UndoRow();
   var f=item;bool here=FavouriteNow(f,rows),city=IsCity(f);string called=city?S(f,"city"):S(f,"server"),land=CountryName(S(f,"country"));
   Place(favouriteList,title(f),which(f),here?called+", in use":"Connect to "+called,here,false,S(f,"city")+", "+land+"\n"+FavouriteDetail(f),here?null:()=>ConnectExit(f),"More for "+called,new[]{here?city?"You are connected to this city.":"You are connected to this exit.":"",land,FavouriteDetail(f)},S(f,"country"),
    new[]{new Act("Rename…",()=>RenameFavourite(f)),new Act("Remove from favourites",()=>RemoveFavourite(f))}.Concat(city?new Act[0]:new[]{new Act(NeverDo,()=>NeverUse(f))}).ToArray());
  }
  if(removed!=null && undoRemove==null)UndoRow();
  if(long1)MoreKey(favouriteList,rows.Count,allFavourites,()=>{allFavourites=!allFavourites;UpdateFavourites();});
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
  checkText.Text=says[0];checkText.Foreground=B(says[1]=="look"?Amber:White);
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
  ForgetKill();killStatus.Text=KillText();bool off=killStatus.Text=="Off",cannot=off && S(Dns,"provider")=="network";      // It cannot be used with your network's own DNS.
  killStatus.Foreground=B(Held || S(state,"killError")!="" || (off && !cannot)?Amber:White);
  TileSays(killTile,"Kill switch: "+killStatus.Text,null);((Button)killTile.Children[0]).ToolTip="Open the kill switch settings";
  if(killFlip!=null){
   killSetting=true;killFlip.IsChecked=killWanted??!off;killSetting=false;killFlip.IsEnabled=!off || (ready && !busy && !cannot);Named(killFlip,off?"Turn on the kill switch":"Turn off the kill switch");
   killFlip.ToolTip=cannot?"The kill switch cannot be used with your network's own DNS.":off?"If the VPN drops, programs use your normal connection. The kill switch blocks the internet until the VPN is back.":"Blocks the internet if the VPN drops.";
  }
  link.Text=installingNow?Outdated?"Helper update needed":"Not set up yet":Headline(working);
  connectionDetail.Text=installingNow?(Outdated?"Windows asks you to approve it. Your settings stay.":"Hopscura needs a helper to see and control the VPN."):working?"":Held?"The kill switch is on and the VPN is down. "+(Os.Win?"Obscura keeps trying to reconnect.":"Disconnect to use your normal connection."):on?InUse()==""?"":IsMine(InUse())?MineTitle:InUse()+" profile":Paused?PauseLeft():phase=="disconnected"?"Connect uses "+Shown(LastProfile()):Yes(state,"missing")?"Install Obscura VPN and sign in first.":S(state,"text")!=""?S(state,"text"):phase=="connecting"?"Obscura is trying to connect…":phase=="disconnecting"?"":"Waiting for the background monitor…";
  if(working){
   jobText.Text=StageText();
   Glide(progressFill,progress.Width*StageDone(),S(Stage(),"stage")=="connecting");
  }else ResetBar(progressFill);
  connectionDetail.Visibility=connectionDetail.Text==""?Visibility.Collapsed:Visibility.Visible;connectionDetail.ToolTip=connectionDetail.Text+(phase=="disconnected" && !Paused && NextText(ChosenRules())!=""?"\n"+NextText(ChosenRules()):"");
  jobRow.Visibility=working?Visibility.Visible:Visibility.Collapsed;ShowSteps(working);if(hareRun!=null)hareRun.Visibility=bunny?Visibility.Visible:Visibility.Collapsed;
  bool stopped=Held && !installingNow;link.Foreground=B(working || installingNow?"#FFF4D9":stopped?Amber:IsOff?Muted:"#FFF4D9");
  // The servers in use. Before connecting, what your settings ask for. While choosing, that, and not the old ones as if they were new.
  bool planned=!on && !Held && !working && (phase=="disconnected" || ServiceOff(state));var plan=planned?Planned(NextRules()):new[]{"—","","—",""};
  bool choosing=working && !disconnecting && !cancelling && !Yes(Stage(),"back") && !Ended,entryOnly=choosing && (Yes(Stage(),"entry") || lastAction=="entry"),found=S(Stage(),"stage")=="connecting";
  string going=found?S(Stage(),"city"):!foreign?goingTo:"";
  bool oldA=on && !choosing,oldB=on && (!choosing || entryOnly);const string choose="Choosing…";
  relay.Text=choosing?choose:on?S(state,"relayCity",S(state,"relay")):plan[0];exit.Text=oldB?S(state,"city"):choosing?(going!=""?going:choose):plan[2];
  if(planned){exit.Text=NextExit()==""?"Fastest":NextExit();}
  relay.Foreground=B(choosing?Muted:White);exit.Foreground=B(exit.Text==choose?Muted:White);
  bool shown=!stopped && !installingNow && (on || planned || phase=="connecting" || working);route.Visibility=shown?Visibility.Visible:Visibility.Collapsed;killOff.Visibility=stopped && Os.Win?Visibility.Visible:Visibility.Collapsed;
  // Without a route, the button has the room.
  bool beside=shown || killOff.Visibility==Visibility.Visible;Grid.SetColumn(act,beside?2:0);Grid.SetColumnSpan(act,beside?1:3);
  // On the way out, the servers fade with the connection.
  route.Opacity=working && !choosing?.55:1;
  flagA.Code=oldA?S(state,"relayCountry"):"";flagB.Code=oldB?S(state,"country"):"";
  cityA.ToolTip=oldA?relay.Text+", "+CountryName(S(state,"relayCountry"))+"\n"+S(state,"relay")+"\n"+HostedBy(S(state,"relayHost")):null;cityB.ToolTip=oldB?exit.Text+", "+CountryName(S(state,"country"))+"\n"+S(state,"server")+"\n"+HostedBy(S(state,"exitHost")):null;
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
  tiles.Visibility=installingNow?Visibility.Collapsed:Visibility.Visible;
  string does=installingNow?(!installing?SetupState:Outdated?"Updating…":"Setting up…"):working?"Cancel":VpnActive?"Disconnect":"Connect";
  ShowToggle(does,working?Stoppable:!busy && !installing && (installingNow || phase=="disconnected" || ServiceOff(state) || VpnActive));
  UpdatePause();UpdateHops(on,installingNow);
  bool filtered=S(policy,"only")!="" || S(policy,"exclude")!="",pinned=S(policy,"relay")!="";
  filterNote.Text=LastProfile()!="" || InUse()!=""?"":pinned?"Entry server "+S(policy,"relay")+" is still chosen. Restore the defaults to let Obscura pick.":filtered?"Your entry server countries still apply.":"";
  filterRow.Visibility=filterNote.Text==""?Visibility.Collapsed:Visibility.Visible;
  UpdatePlaces();UpdateFavourites();
  UpdateMap();UpdateRecent();UpdateHare();
  // The map shows it already.
  lastTile.Visibility=lastShown && lastTile.Tag!=null && map==null?Visibility.Visible:Visibility.Collapsed;
 }
}
