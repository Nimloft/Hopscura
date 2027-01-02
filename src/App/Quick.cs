using System;
using System.Collections.Generic;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Two quick ways in: search (Ctrl+K) and the mini window.
partial class Desktop {
 sealed class Hit {public string Title,About,Words="";public Action Go;public bool Last;}         // Last: after everything else, and only once something is typed
 // Ctrl+1 to Ctrl+5 open the places at the top, Ctrl+Tab the next page of a place, and Esc leaves a profile's form.
 // Tab is looked at before the page gets it. The others only when nothing on the page wanted them, such as an open list.
 bool OnKey(Key key,ModifierKeys held,bool early){
  int group=GroupOf(page);
  if(early){
   if(key!=Key.Tab || group<0 || Groups[group].Length<2 || (held!=ModifierKeys.Control && held!=(ModifierKeys.Control|ModifierKeys.Shift)))return false;
   var pages=Groups[group];int next=pages[(Array.IndexOf(pages,page)+(held==ModifierKeys.Control?1:pages.Length-1))%pages.Length];
   if(Went(next))foreach(Button b in Find<StackPanel>("Tabs").Children)if((int)b.DataContext==next)b.Focus(NavigationMethod.Tab);
   return true;
  }
  if(key==Key.Escape && held==ModifierKeys.None && page==1 && editor!=null){if(Went(1))IntoPage();return true;}
  int place=key>=Key.NumPad1 && key<=Key.NumPad9?key-Key.NumPad1:key-Key.D1;
  if(held!=ModifierKeys.Control || place<0 || place>=Groups.Length)return false;
  if(Went(Groups[place][0]))places[place].Focus(NavigationMethod.Tab);
  return true;
 }
 bool Went(int to){bool done=false;Safe(()=>done=Open(to));return done;}
 // Keeps the keyboard on the page when what it was on has gone.
 void IntoPage(){content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));}
 // Where each setting lives, and other words people may type for it.
 static readonly string[] SettingPlaces={
  (Os.Win?"Start with Windows|6|startup boot":"Start when you sign in|6|startup boot"),"Connect when Hopscura starts|6|automatic auto launch startup boot","Close to tray|6|minimise minimize background","Look|6|appearance theme dark light text size font zoom","Show the route map|6|map",
  "Check for updates|6|version","Show notifications|6|alerts","Obscura settings|12|post-quantum","Connection problems and extras|12|packet padding tcp tls tunnel small mtu hotel","Local network|5|lan printers devices sharing",(Os.Win?"Reach local networks behind your router|5":"Reach local networks outside the VPN|5")+"|lan local network access nas printer","WireGuard key|12|rotate daily change connection","Entry server|1|first hop relay pin choose","Only exit at servers Mullvad owns|1|owned rented hardware","Hosting companies to avoid for your exit|1|datapacket m247 provider datacentre exclude host",(Os.Win?"Official Obscura app|12|close quit hide tray subscription":"Your Obscura account|12|subscription"),"Slow connection warning|6|limit latency","Backup|13|export import restore","Diagnostics|13|bug report log","Remove Hopscura|13|uninstall delete",
  "Kill switch|5|block internet drop firewall protection page","Allowed entry servers|5|blocked rules firewall relay first hop country","Choose a provider|7|dns control d nextdns quad9 cloudflare adguard filter spread oblivious hide ip","DNS speed from your exit|7|benchmark","Obscura content blocking|7|ads trackers malware adult",
  GuardTitle+"|2|wifi untrusted public trust protection other networks",TrustOffTitle+"|2|home wifi trusted off automatic","Your networks|2|trusted linked wifi","Profile for a program|8|app game","Schedule|8|time timer","Change exit regularly|8|rotate rotation",SlowTitle+"|8|slow latency loss automatic switch change exit","Keyboard shortcuts|6|hotkey keys",
  "Privacy check|9|leak ipv6 dns test","Why won't a site load?|9|website blocked","Compare three routes|9|benchmark","Speed of this exit|9|download upload mbps","Timeline|10|events log route history","Last 7 days|10|summary week","Exits by time of day|10|hours","Keep a timeline|6|events log history"};
 List<Hit> Everything(){
  var all=new List<Hit>();Action<string,string,string,Action> add=(t,a,w,g)=>all.Add(new Hit{Title=t,About=a,Words=w,Go=g});
  bool on=S(state,"state")=="connected";
  // While something runs, the same button cancels it.
  if(busy){if(Stoppable)add("Cancel",StageText(),"stop",CancelJob);}
  else if(!ready && !preview)add(SetupState,"Action","install connect start",Install);
  else if(on || VpnActive)add("Disconnect","Action","stop off",ToggleVpn);else add("Connect",Paused?"Ends the pause":"With "+Shown(LastProfile()),"start on resume",ToggleVpn);
  if(Paused && !busy){add(StayOffTitle,"Ends the pause","stop off",StayOff);add(AddTitle,"Makes the pause longer","more extend",PauseLonger);}
  if(SignIn!="" && !busy)add(SignTitle,"Action","hotel captive portal wifi page login",SignInNow);
  if(on){
   add(ChangeExit,"Action","find new switch server",NewExit);
   add(ChangeEntry,"Action","find new switch server relay first hop",NewEntry);
   add(OtherServer(),"Action","another switch same city change server",SwitchCity);
   add("Check privacy","Action","leak test ipv6",RunPrivacy);
   add("Test the speed of this exit","Action","download upload",()=>{Open(CheckPage);SpeedTest();});
   if(S(Dns,"provider")!="obscura" || S(Dns,"health")=="paused")add(S(Dns,"health")=="paused"?"Resume DNS filter":"Pause DNS filter for 5 minutes","Action","ads",()=>Send(new Map{{"action","dns"},{"mode",S(Dns,"health")=="paused"?"resume":"pause"},{"minutes",5}}));
   foreach(int m in PauseTimes){int n=m;add("Pause the VPN for "+PauseTime(n),"Action","off disconnect stop timer resume",()=>PauseVpn(n));}
   add("Pause the VPN for another length","Action","off disconnect stop timer minutes hours",PauseOwn);
  }
  add("Mini window","Action","small compact float",()=>ShowMini(true));
  add("Welcome guide","Action","start help setup",()=>{step=0;tasks=null;Open(WelcomePage);});
  // The kill switch is in the list of settings, with more words to find it by.
  foreach(int i in NavOrder.Where(x=>x!=5)){int n=i;add(Pages[i],Pages[n]==PathOf(n)?"Page":PlaceNames[GroupOf(n)],"page",()=>Open(n));}
  add("Connect with My settings","Route","",()=>{Remember(Own());Connect(Own(),false,false);});add("Edit My settings","Route","change route entry server",()=>{if(Open(1))EditProfile(Mine);});
  add("New profile for maximum privacy","Profile","preset strict trusted countries jurisdiction owned",()=>{if(Open(1))NewPrivate();});
  foreach(var name in Names()){var n=name;add("Connect with "+n,"Profile","",()=>{Remember(n);Connect(n,false,false);});add("Edit "+n,"Profile","change",()=>{if(Open(1))EditProfile(n);});}
  // A city without a name is in the list of cities already.
  foreach(var item in Favourites()){
   var f=item;string name=S(f,"name");if(IsCity(f) && name=="")continue;
   add("Connect to "+(name!=""?name:S(f,"city")+", "+S(f,"server")),"Favourite"+(name==""?"":"  ·  "+(IsCity(f)?S(f,"city"):S(f,"server"))),CountryName(S(f,"country"))+" "+S(f,"city"),()=>ConnectExit(f));
  }
  if(Blocked().Count>0)add(NeverTitle,PathOf(1),"block blocked avoid exit again",()=>{if(Open(1))Reveal(NeverTitle);});
  if(on)add(NeverDo,"Action","block avoid bad exit",()=>NeverUse(ServerHere()));
  var rules=ChosenRules();string avoided=S(rules,"hosts");bool owned=Yes(rules,"owned");
  add("Connect to a server Mullvad owns","Fastest exit outside your country","owned hardware not rented",()=>Send(There("",S(rules,"exclude"),true)));
  foreach(var code in Served("exits").OrderBy(CountryName)){var c=code;add("Connect to "+CountryName(c),RouteGap("Countries",c,"",avoided,owned)==""?"Fastest exit there":owned?"No exits your settings allow":"Only at companies you avoid",c+" country",()=>Send(There(c,"",owned)));}
  if(ExitServers().Count>0)add(PlaceTitle,"Action","exit location pick",ChoosePlace);
  all.AddRange(PlaceHits(true));
  foreach(var p in SettingPlaces.Where(x=>Os.Win || !System.Text.RegularExpressions.Regex.IsMatch(x,"^(Keyboard|Remove)"))){var x=p.Split('|');int n=int.Parse(x[1]);add(x[0],PathOf(n),x[2],()=>{if(Find1(n))Reveal(x[0]);});}
  return all;
 }
 // The options of a route are in the form, so that opens for the profile in use.
 bool Find1(int n){
  if(!Open(n))return false;
  if(n==1)EditProfile(LastProfile()==""?Mine:LastProfile());return true;
 }
 // Every typed word must start a word of the entry. Titles that begin with the text come first.
 static List<Hit> Match(List<Hit> all,string typed,int few=9){
  var words=typed.ToLowerInvariant().Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
  if(words.Length==0)return all.Where(h=>!h.Last).Take(few).ToList();
  Func<Hit,int> score=h=>{
   string title=h.Title.ToLowerInvariant();var own=(title+" "+h.About.ToLowerInvariant()+" "+h.Words.ToLowerInvariant()).Split(' ',',','-').Concat(title.Split(' ',','));
   if(!words.All(w=>own.Any(o=>o.StartsWith(w))))return -1;
   return h.Last?1:title.StartsWith(typed.Trim().ToLowerInvariant())?3:words.All(w=>title.Split(' ',',').Any(o=>o.StartsWith(w)))?2:1;
  };
  return all.Select((h,i)=>new{h,i,s=score(h)}).Where(x=>x.s>0).OrderByDescending(x=>x.s).ThenBy(x=>x.h.Last).ThenBy(x=>x.i).Take(Math.Max(30,few)).Select(x=>x.h).ToList();
 }
 void Reveal(string words){
  window.Dispatcher.BeginInvoke(new Action(()=>{
   var found=Titled(words);
   if(found==null)return;
   Unfold(found);content.UpdateLayout();
   var scroll=Find<ScrollViewer>("Scroll");scroll.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset+found.TranslatePoint(new Point(0,0),scroll).Y-24));
  }),DispatcherPriority.Loaded);
 }
 FrameworkElement Titled(string words){return Under(content).FirstOrDefault(e=>(e is TextBlock && ((TextBlock)e).Text==words) || (e is CheckBox && words.Equals(((CheckBox)e).Content)));}
 static IEnumerable<FrameworkElement> Under(DependencyObject root){
  for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var c=VisualTreeHelper.GetChild(root,i);if(c is FrameworkElement)yield return (FrameworkElement)c;foreach(var x in Under(c))yield return x;}
 }
 // "places": only these, instead of the whole app.
 Border SearchCard(Action<Hit> pick,out TextBox field,List<Hit> places=null){
  var all=places??Everything();var body=new DockPanel();int at=0;var hits=new List<Hit>();
  if(places!=null){var title=Text(body,PlaceTitle,15,White,true);title.Margin=new Thickness(4,0,0,10);DockPanel.SetDock(title,Dock.Top);}
  var top=Add(body,new DockPanel());DockPanel.SetDock(top,Dock.Top);
  Icon(top,"\U000F03F4",Muted,16).Margin=new Thickness(4,0,12,0);
  var box=field=Named(Add(top,new TextBox{MaxLength=80,FontSize=16}),places==null?"Search Hopscura":"City, country or server");
  var rows=new StackPanel();var scroll=Add(body,new ScrollViewer{Content=rows,Margin=new Thickness(0,10,0,0),MaxHeight=372,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false});
  Action mark=()=>{for(int i=0;i<hits.Count;i++){var row=(Border)rows.Children[i];row.Background=i==at?B("#38221A"):Brushes.Transparent;if(i==at)row.BringIntoView();}};
  Action list=()=>{
   hits=Match(all,box.Text,places==null?9:100);at=0;rows.Children.Clear();
   foreach(var hit in hits){
    var h=hit;var line=new DockPanel();var about=Text(line,h.About,12,Muted);about.Margin=new Thickness(14,0,0,0);DockPanel.SetDock(about,Dock.Right);Text(line,h.Title);
    var row=Add(rows,new Border{Padding=new Thickness(12,8,12,9),CornerRadius=new CornerRadius(6),Cursor=Cursors.Hand,Child=line});Named(row,h.Title);
    row.MouseMove+=(o,e)=>{int n=rows.Children.IndexOf((Border)o);if(n!=at){at=n;mark();}};
    row.MouseLeftButtonUp+=(o,e)=>pick(h);
   }
   if(hits.Count==0)Text(rows,places==null?"Nothing matches. Try a country, a profile or a setting.":"Nothing matches. Try a city, a country or a server such as nl-ams.",13,Muted).Margin=new Thickness(12,8,12,9);
   scroll.ScrollToTop();mark();
  };
  box.TextChanged+=(o,e)=>list();
  box.PreviewKeyDown+=(o,e)=>{
   if((e.Key==Key.Down || e.Key==Key.Up) && hits.Count>0){at=(at+(e.Key==Key.Down?1:hits.Count-1))%hits.Count;mark();e.Handled=true;}
   else if(e.Key==Key.Enter && hits.Count>0){e.Handled=true;pick(hits[at]);}
  };
  list();
  return new Border{Margin=new Thickness(24),Padding=new Thickness(16),CornerRadius=new CornerRadius(14),Background=B("#1B1918"),BorderBrush=B("#3A3735"),BorderThickness=new Thickness(1),Child=body,Effect=new DropShadowEffect{BlurRadius=24,ShadowDepth=4,Opacity=.55}};
 }
 bool searching;
 void Search(){ShowSearch(null);}
 void ShowSearch(List<Hit> places){
  if(searching || window.OwnedWindows.Count>0)return;
  Hit chosen=null;TextBox field;
  var dialog=Plain(608);dialog.Owner=window;dialog.WindowStartupLocation=WindowStartupLocation.Manual;
  var card=SearchCard(h=>{chosen=h;dialog.Close();},out field,places);dialog.Content=card;Scale(card);
  var at=window.PointToScreen(new Point(window.ActualWidth/2,74*zoom));var spot=new Point();spot=new Point(at.X/window.DesktopScaling,at.Y/window.DesktopScaling);
  dialog.Left=spot.X-dialog.Width/2;dialog.Top=spot.Y;
  dialog.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Escape)dialog.Close();};
  bool closing=false;dialog.Closing+=(o,e)=>closing=true;
  dialog.Deactivated+=(o,e)=>{if(!closing)dialog.Close();};                 // Clicking elsewhere closes it.
  dialog.ContentRendered+=(o,e)=>field.Focus();
  searching=true;try{dialog.ShowDialog();}finally{searching=false;}
  if(chosen!=null)Safe(chosen.Go);
 }
 // A borderless window in the app's style, sized to its content.
 Window Plain(double width){
  var w=new Window{Title="Hopscura",WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
   SizeToContent=SizeToContent.Height,Width=width*zoom,FontFamily=window.FontFamily,FontSize=14,UseLayoutRounding=true,Icon=window.Icon};
  return w;
 }

 // ---- Mini window
 Window mini;TextBlock miniName,miniInfo;Button miniGo;Border miniDot;
 void ToggleVpn(){
  if(!ready){Install();return;}
  if(busy){CancelJob();if(page==0)UpdateOverview();return;}
  if(VpnActive)Send(new Map{{"action","disconnect"}});else ConnectNow();
 }
 Border MiniCard(Action open,Action close){
  var row=new DockPanel();var right=Line(row);DockPanel.SetDock(right,Dock.Right);
  miniGo=Btn(right,"",()=>FromTray(ToggleVpn));miniGo.MinWidth=104;miniGo.Margin=new Thickness(10,0,6,0);
  foreach(var x in new[]{"\U000F032C|Open Hopscura","\U000F01C0|Close to the tray"}){
   var b=Btn(right,"",x.StartsWith("\U000F032C")?open:close);b.Content=Glyph(x.Split('|')[0]);b.ToolTip=x.Split('|')[1];Named(b,x.Split('|')[1]);b.Padding=new Thickness(9,8,9,8);b.MinHeight=34;b.Background=Brushes.Transparent;b.Margin=new Thickness(0);
  }
  miniDot=Add(row,new Border{Width=20,Height=5,CornerRadius=new CornerRadius(3),Margin=new Thickness(4,0,14,0),VerticalAlignment=VerticalAlignment.Center});
  var words=Add(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center});
  miniName=Text(words,"",15,White,true);miniInfo=Text(words,"",12,Muted);
  foreach(var t in new[]{miniName,miniInfo}){t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;}
  UpdateMini();
  return new Border{Margin=new Thickness(12),Padding=new Thickness(14,11,8,11),CornerRadius=new CornerRadius(12),Background=B("#141211"),BorderBrush=B("#3A3735"),BorderThickness=new Thickness(1),Child=row,Effect=new DropShadowEffect{BlurRadius=12,ShadowDepth=2,Opacity=.45}};
 }
 static TextBlock Glyph(string glyph){var t=new TextBlock{Text=glyph,FontSize=14,FontFamily=Glyphs};t.Foreground=B(Muted);return t;}
 void UpdateMini(){
  if(miniName==null)return;
  bool on=S(state,"state")=="connected",slow=S(state,"health")=="slow",working=busy && !Quiet;
  miniName.Text=!ready && !preview?(SetupState):working?StageText():Held?"Internet blocked":on?S(state,"city"):Paused?"VPN is paused":S(state,"state")=="disconnected"?"VPN is off":S(state,"state")=="connecting"?"Connecting…":"Checking…";
  miniInfo.Text=!ready && !preview?(Outdated?"This version needs it":"Approve the background helper"):working?"Working":Held?"Kill switch is on":Paused?PauseEnds():!on?Shown(LastProfile()):(slow?(S(state,"reason")=="loss"?"LOSS  ·  ":"SLOW  ·  "):"")+(Latency(state)==""?"":Latency(state)+"  ·  ")+"via "+S(state,"relayCity",S(state,"relay"));
  miniName.ToolTip=miniName.Text;miniInfo.Foreground=B(slow || Held?Amber:Muted);
  miniDot.Background=B(!ready && !preview?"#8A847C":Held || slow?Amber:on?"#FF6A33":"#45413D");
  miniGo.Background=B(!busy && !VpnActive?"#FF6A33":"#211F1E");miniGo.Foreground=B(!busy && !VpnActive?"#171310":White);
  miniGo.Content=!ready && !preview?(Outdated?"Update":"Set up"):busy?"Cancel":VpnActive?"Disconnect":"Connect";
  miniGo.IsEnabled=busy?Stoppable:!installing;
 }
 void ShowMini(bool on){
  if(!on){if(mini!=null)mini.Hide();return;}
  if(mini==null){
   mini=Plain(424);mini.Topmost=true;
   var card=MiniCard(Restore,()=>mini.Hide());mini.Content=card;Scale(card);
   card.MouseLeftButtonDown+=(o,e)=>{mini.DragMove();Save("MiniSpot",(int)mini.Left+","+(int)mini.Top);};
   var shown=mini;shown.Closing+=(o,e)=>{if(!exiting && mini==shown){e.Cancel=true;shown.Hide();}};
   mini.WindowStartupLocation=WindowStartupLocation.Manual;
   var room=SystemParameters.WorkArea;int x,y;var p=Value("MiniSpot").Trim('"').Split(',');
   bool kept=p.Length==2 && int.TryParse(p[0],out x) && int.TryParse(p[1],out y) && x>=SystemParameters.VirtualScreenLeft-20 && y>=SystemParameters.VirtualScreenTop-20
    && x+200<SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth && y+60<SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight;
   mini.Left=kept?int.Parse(p[0]):room.Right-mini.Width-8;mini.Top=kept?int.Parse(p[1]):room.Bottom-104*zoom;
  }
  UpdateMini();mini.Show();window.Hide();
 }
}
