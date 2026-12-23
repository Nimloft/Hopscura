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

// The Overview page.
partial class Desktop {
 Grid currentHero;
 Border routeCard,setupCard,offerCard,portCard,killTip;
 TextBlock offerText;
 static void SetupStep(Panel p,string n,string title,string hint){
  var line=Add(p,new DockPanel{Margin=new Thickness(0,5,0,5)});
  var num=Mono(line,n,Accent,14);num.Margin=new Thickness(0,0,16,0);
  var col=Add(line,new StackPanel());
  Text(col,title,15,White,true);
  Text(col,hint,13,Muted).Margin=new Thickness(0,3,0,0);
 }
 void ResizeHero(object sender,SizeChangedEventArgs args){
  if(currentHero!=null)currentHero.Height=HeroHeight(window.ActualHeight);
 }
 static double HeroHeight(double room){return room<730?162:186;}
 // On the banner, which looks the same in both themes. Orange is for the button that needs pressing.
 static void OnBanner(Button b,bool primary){b.Background=B(primary?"#FF6025":"!#3A3638");b.Foreground=B(primary?"#180E0B":"!"+White);}
 TextBlock Chip(Panel p,string glyph,string name,int target,out Button chip){
  var line=new StackPanel{Orientation=Orientation.Horizontal};
  Icon(line,glyph,"!#D6CDCA",13).Margin=new Thickness(0,1,7,0);
  if(name!="")Text(line,name,13,"!#D6CDCA").Margin=new Thickness(0,0,5,0);
  var value=Text(line,"",13,"!"+White,true);value.TextWrapping=TextWrapping.NoWrap;value.TextTrimming=TextTrimming.CharacterEllipsis;value.MaxWidth=150;
  chip=Btn(p,"",()=>Open(target));chip.Content=line;chip.Background=B("!#CC191719");chip.MinHeight=28;chip.Padding=new Thickness(10,4,11,5);chip.Margin=new Thickness(0,0,8,0);
  return value;
 }
 void Overview(){
  var hero=Add(content,new Grid{Height=186,Background=B("!#201F21"),Margin=new Thickness(0,0,0,16)});
  hero.SizeChanged+=(o,e)=>{hero.Clip=new RectangleGeometry(new Rect(0,0,hero.ActualWidth,hero.ActualHeight),14,14);};
  hero.Loaded+=(o,e)=>hero.Height=HeroHeight(window.ActualHeight);
  currentHero=hero;
  var skyline=Add(hero,new Skyline{IsHitTestVisible=false});
  RenderOptions.SetEdgeMode(skyline,EdgeMode.Aliased);
  hareRun=Add(hero,new HareRun{IsHitTestVisible=false,Margin=new Thickness(350,0,0,0)});
  RenderOptions.SetEdgeMode(hareRun,EdgeMode.Aliased);
  var summary=Add(hero,new StackPanel{Margin=new Thickness(24,0,0,0),VerticalAlignment=VerticalAlignment.Center,Width=400,HorizontalAlignment=HorizontalAlignment.Left});
  link=Text(summary,"",29,"!"+White,true);
  connectionDetail=Text(summary,"",14,"!#D6CDCA");connectionDetail.Margin=new Thickness(0,2,0,0);
  connectionDetail.TextWrapping=TextWrapping.NoWrap;connectionDetail.TextTrimming=TextTrimming.CharacterEllipsis;
  progress=Bar(summary,285,out progressFill);progress.HorizontalAlignment=HorizontalAlignment.Left;progress.Margin=new Thickness(0,17,0,17);
  chips=Line(summary);chips.Margin=new Thickness(0,9,0,11);Button killChip;
  dnsStatus=Chip(chips,"\uE774","",DnsPage,out dnsChip);
  killStatus=Chip(chips,"\uE72E","Kill switch",5,out killChip);
  Named(dnsChip,"DNS settings");Named(killChip,"Kill switch settings");
  var press=Line(summary);
  toggle=Btn(press,"Connect",ToggleVpn,true);toggle.MinWidth=132;
  switchRoute=Btn(press,"Find a new exit",NewExit);
  switchCity=Btn(press,"Same city",SwitchCity);OnBanner(switchCity,false);Named(switchCity,"Another server in the same city");
  var held=Box(content,"#3A2A17");killCard=(Border)held.Parent;
  var heldRow=Add(held,new DockPanel());
  var heldButtons=Line(heldRow);DockPanel.SetDock(heldButtons,Dock.Right);
  Btn(heldButtons,"Turn off kill switch",KillOff).Margin=new Thickness(12,0,0,0);
  var heldText=Add(heldRow,new StackPanel());
  Text(heldText,"The kill switch is blocking the internet",16,White,true);
  Text(heldText,"The VPN is down. Obscura keeps trying to reconnect. If it cannot, turn the kill switch off.",13,"#E8D9C4").Margin=new Thickness(0,3,0,0);
  var ask=Box(content,"#302320");offerCard=(Border)ask.Parent;
  var askRow=Add(ask,new DockPanel());
  var askButtons=Line(askRow);DockPanel.SetDock(askButtons,Dock.Right);
  Btn(askButtons,"Switch",()=>Answer(true),true);Btn(askButtons,"Not now",()=>Answer(false)).Margin=new Thickness(0);
  offerText=Text(askRow,"",15,White,true);
  var port=Box(content,"#302320");portCard=(Border)port.Parent;
  var portRow=Add(port,new DockPanel());
  var portButtons=Line(portRow);DockPanel.SetDock(portButtons,Dock.Right);
  Btn(portButtons,"Reconnect",()=>{portHidden="";Reconnect();}).Margin=new Thickness(12,0,8,0);Btn(portButtons,"Hide",()=>{portHidden=PortPlace;UpdateOverview();}).Margin=new Thickness(0);
  var portText=Add(portRow,new StackPanel());
  Text(portText,"Obscura is using port 53",16,White,true);
  Text(portText,"That port is meant for DNS, so some networks slow it down or inspect it. Obscura chooses the port when it connects. Reconnecting may pick another one.",13,"#E8D9C4").Margin=new Thickness(0,3,0,0);
  var tip=Box(content);killTip=(Border)tip.Parent;
  var tipRow=Add(tip,new DockPanel());
  var tipButtons=Line(tipRow);DockPanel.SetDock(tipButtons,Dock.Right);
  Btn(tipButtons,"Turn on",()=>KillOn(true)).Margin=new Thickness(12,0,8,0);Btn(tipButtons,"Not now",()=>{Save("KillTip","0");UpdateOverview();}).Margin=new Thickness(0);
  var tipText=Add(tipRow,new StackPanel());
  Text(tipText,"Turn on the kill switch?",16,White,true);
  Text(tipText,"It is off, so programs use your normal connection if the VPN drops. Turning it on also stops connections Hopscura cannot move into the VPN, such as a call that was already open.",13,Muted).Margin=new Thickness(0,3,0,0);
  var first=Box(content);
  setupCard=(Border)first.Parent;
  SetupStep(first,"01","Prepare your profiles","You can create and edit them before setting up the helper.");
  SetupStep(first,"02","Approve the helper when you’re ready","Windows will ask for administrator approval to install the background tasks.");
  SetupStep(first,"03","Connect from the app or Stream Deck","The keys keep working when you close this window.");
  var top=Box(content);
  routeCard=(Border)top.Parent;
  if(Value("RouteMap")!="0"){
   mapCard=Add(content,new Border{Background=B("!#202022"),CornerRadius=new CornerRadius(12),BorderBrush=B("#333335"),BorderThickness=new Thickness(1),Padding=new Thickness(1),Margin=new Thickness(0,0,0,14)});
   map=new RouteMap{Height=172,IsHitTestVisible=false};mapCard.Child=map;RenderOptions.SetEdgeMode(map,EdgeMode.Unspecified);Named(map,"Map of your route");
  }
  var path=Add(top,new Grid());
  path.ColumnDefinitions.Add(new ColumnDefinition());path.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(104)});path.ColumnDefinitions.Add(new ColumnDefinition());
  var a=Add(path,new StackPanel());var b=Add(path,new StackPanel());Grid.SetColumn(b,2);
  var arrow=Add(path,new Grid{Margin=new Thickness(0,0,28,0),VerticalAlignment=VerticalAlignment.Center});Grid.SetColumn(arrow,1);
  Add(arrow,new System.Windows.Shapes.Line{X1=0,X2=72,Y1=0,Y2=0,Stroke=B("#A45B40"),StrokeThickness=2,StrokeDashArray=new DoubleCollection{2,3},VerticalAlignment=VerticalAlignment.Center});
  var point=Add(arrow,new Border{Background=B("#3F2B24"),Width=32,Height=32,CornerRadius=new CornerRadius(16),HorizontalAlignment=HorizontalAlignment.Center});
  var icon=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};point.Child=icon;Icon(icon,"\uE72A");
  relay=Endpoint(a,"01","Obscura relay",out relayCode,out relayId);
  exit=Endpoint(b,"02","Mullvad exit",out exitCode,out exitId);
  Gap(top,16);Add(top,new Border{Height=1,Background=B("#383739")});Gap(top,14);
  var metrics=Columns(top,3);transport=Metric(metrics,"\uE72E","Transport");latency=Metric(metrics,"\uE9D9","Latency");verdict=Metric(metrics,"\uE73E","Route check");
  portNote=Text((Panel)transport.Parent,"",13,Muted);portNote.Margin=new Thickness(0,1,0,0);
  latencyNote=Text((Panel)latency.Parent,"",13,Muted);latencyNote.Margin=new Thickness(0,1,0,0);
  advice=Add(top,new DockPanel{Margin=new Thickness(0,12,0,0)});
  healthReason=Text(advice,"",13,Muted);
  var connect=Box(content);
  Text(connect,"Connection profile",17,White,true);Gap(connect,12);
  var bar=Add(connect,new DockPanel());
  var buttons=Line(bar);DockPanel.SetDock(buttons,Dock.Right);
  Btn(buttons,"Edit profiles",()=>{Open(1);if(LastProfile()!="")EditProfile(LastProfile());}).Margin=new Thickness(0);
  selected=ProfileChoice(bar);selected.MinWidth=180;
  filterNote=Text(connect,"",13,Muted);filterNote.Margin=new Thickness(0,9,0,0);
  Gap(connect,16);
  var flags=Columns(connect,3);
  strictStatus=Flag(flags,"\uEA18","Strict mode");
  splitStatus=Flag(flags,"\uE8AB","Different countries");
  networkStatus=Flag(flags,"\uE701","Network");
  var saved=Box(content);
  var heading=Add(saved,new DockPanel());
  addFavourite=Btn(Line(heading),"Add this exit",()=>{
   var rows=Favourites();
   if(rows.Count>=12)throw new Exception("You can keep 12 favourites. Remove one first.");
   if(S(state,"exit")=="" || rows.Any(f=>S(f,"id")==S(state,"exit")))return;
   rows.Add(new Map{{"id",S(state,"exit")},{"server",S(state,"server")},{"city",S(state,"city")},{"country",S(state,"country")}});
   Save("Favourites",rows);UpdateFavourites();
  });
  addFavourite.Margin=new Thickness(0);DockPanel.SetDock((UIElement)addFavourite.Parent,Dock.Right);
  Text(heading,"Favourite exits",17,White,true);
  favouriteList=Add(saved,new StackPanel{Margin=new Thickness(0,6,0,0)});favouriteLook=null;
  var actions=Find<StackPanel>("PageActions");
  dns=Btn(actions,"Check privacy",RunPrivacy);
  Btn(actions,"Mini window",()=>ShowMini(true)).Margin=new Thickness(0);
  UpdateOverview();
 }
 void UpdateFavourites(){
  bool on=S(state,"state")=="connected";
  var rows=Favourites();string now=on?S(state,"exit"):"";
  bool known=rows.Any(f=>S(f,"id")==now);
  addFavourite.Content=known?"Added":"Add this exit";addFavourite.IsEnabled=on && now!="" && !known;
  string look=string.Join(",",rows.Select(f=>S(f,"id")))+"|"+now+"|"+busy+ready;
  if(look==favouriteLook)return;                      // Rebuilding every second would drop the keyboard focus.
  favouriteLook=look;favouriteList.Children.Clear();
  if(rows.Count==0){Hint(favouriteList,"Connect to an exit you like, then choose Add this exit to keep it here.");return;}
  foreach(var item in rows){
   var f=item;bool here=S(f,"id")==now;
   var line=Item(favouriteList);
   var right=Line(line);DockPanel.SetDock(right,Dock.Right);
   var go=Btn(right,here?"Connected":"Connect",()=>ConnectExit(f));go.IsEnabled=!here && !busy && (ready || preview);go.MinWidth=104;
   Named(go,"Connect to "+S(f,"server"));
   var remove=Btn(right,"Remove",()=>{var left=Favourites();left.RemoveAll(x=>S(x,"id")==S(f,"id"));Save("Favourites",left);UpdateFavourites();});remove.Margin=new Thickness(0);
   Named(remove,"Remove "+S(f,"server"));
   Text(line,S(f,"city")+", "+CountryName(S(f,"country")),15,White,true).Margin=new Thickness(0,0,12,0);
   Mono(line,S(f,"server"));
  }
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
  setupCard.Visibility=installingNow?Visibility.Visible:Visibility.Collapsed;
  routeCard.Visibility=installingNow?Visibility.Collapsed:Visibility.Visible;
  killCard.Visibility=Held && !installingNow?Visibility.Visible:Visibility.Collapsed;
  offerCard.Visibility=Offer!=null && !busy && !installingNow?Visibility.Visible:Visibility.Collapsed;
  if(Offer!=null)offerText.Text=OfferText(Offer);
  portCard.Visibility=Port53(state,portHidden) && !busy && !installingNow?Visibility.Visible:Visibility.Collapsed;
  // One question at a time, and not where it cannot be used: with your network's own DNS.
  killTip.Visibility=TipKill(state,Value("KillTip")) && !busy && !installingNow && portCard.Visibility!=Visibility.Visible && offerCard.Visibility!=Visibility.Visible?Visibility.Visible:Visibility.Collapsed;
  killStatus.Text=KillText();killStatus.Foreground=B("!"+(Held || S(state,"killError")!=""?Amber:killStatus.Text=="On"?Good:White));
  link.Text=installingNow?"Set up Hopscura":on?"Connected":state.Count==0?"Checking connection":Yes(state,"missing")?"Obscura not found":phase=="disconnected"?"Disconnected":phase=="disconnecting"?"Disconnecting…":phase=="connecting"?"Connecting…":"Status unavailable";
  connectionDetail.Text=installingNow?"Enable live status and silent VPN controls.":on?"Via "+S(state,"relayCity",S(state,"relay"))+" to "+S(state,"city"):phase=="disconnected"?"Ready: "+(LastProfile()==""?AnyExit:LastProfile()):Yes(state,"missing")?"Install Obscura VPN and sign in first.":S(state,"text")!=""?S(state,"text"):"Waiting for the background monitor…";
  bool working=busy && !installingNow && !Quiet;
  if(working){
   link.Text=cancelling?"Cancelling…":disconnecting?"Disconnecting…":S(Stage(),"stage")=="test"?"Testing exits…":S(Stage(),"stage")=="connecting"?"Connecting…":"Finding an exit…";
   connectionDetail.Text=StageText();
   progressFill.Width=progress.Width*StageDone();
  }
  progress.Visibility=working?Visibility.Visible:Visibility.Collapsed;
  ((FrameworkElement)toggle.Parent).Margin=new Thickness(0,installingNow?14:0,0,0);
  chips.Visibility=working || installingNow?Visibility.Collapsed:Visibility.Visible;
  relay.Text=on?S(state,"relayCity",S(state,"relay")):phase=="disconnected"?"No relay":"Unavailable";
  exit.Text=on?S(state,"city"):phase=="disconnected"?"No exit":"Unavailable";
  relay.ToolTip=relay.Text;exit.ToolTip=exit.Text;
  relayCode.Text=on?S(state,"relayCountry","—"):"—";exitCode.Text=on?S(state,"country","—"):"—";
  relayId.Text=S(state,"relay","First hop");exitId.Text=S(state,"server","Second hop");
  transport.Text=S(state,"transport","—").ToUpperInvariant();
  portNote.Text=on && Num(state,"port")>0?"Port "+Num(state,"port"):"";portNote.Foreground=B(Num(state,"port")==53?Amber:Muted);
  latency.Text=Val(state,"ms")==null?"—":S(state,"ms")+" ms";
  verdict.Text=S(state,"route","—");verdict.Foreground=B(verdict.Text=="Match"?Good:verdict.Text=="—"?Muted:Amber);
  UpdateHealth(on);
  strictStatus.Text=Yes(policy,"strict")?"On":"Off";
  splitStatus.Text=Yes(policy,"split")?"On":"Off";
  networkStatus.Text=S(state,"networkProfile")==""?"Manual":S(state,"networkProfile");
  networkStatus.MaxWidth=95;networkStatus.TextWrapping=TextWrapping.NoWrap;networkStatus.TextTrimming=TextTrimming.CharacterEllipsis;networkStatus.ToolTip=networkStatus.Text;
  string dnsLook=S(Dns,"health")=="paused"?"Filter paused":DnsProblem!=""?"Not answering":S(Dns,"name").Split(',')[0];
  dnsStatus.Text=dnsLook;dnsStatus.ToolTip=S(Dns,"name");dnsStatus.Foreground=B("!"+(DnsProblem!="" || dnsLook=="Filter paused"?Amber:White));
  dnsChip.Visibility=on && dnsLook!=""?Visibility.Visible:Visibility.Collapsed;
  toggle.Content=installingNow?(installing?"Setting up…":"Set up helper"):working?"Cancel":VpnActive?"Disconnect":"Connect";
  toggle.IsEnabled=working?!cancelling && !disconnecting:!busy && !installing && (installingNow || phase=="disconnected" || VpnActive);
  OnBanner(toggle,toggle.Content as string!="Disconnect" && toggle.Content as string!="Cancel");
  switchRoute.Visibility=on && !working && !installingNow?Visibility.Visible:Visibility.Collapsed;
  switchRoute.IsEnabled=on && !busy && !installingNow;dns.IsEnabled=switchRoute.IsEnabled;
  string used=on?UsedProfile():"";switchRoute.ToolTip="Connects to an exit you have not used in the last 30 minutes, with "+(used==""?"any exit outside your country":"your profile "+used)+".";
  switchCity.Visibility=switchRoute.Visibility;switchCity.IsEnabled=switchRoute.IsEnabled;
  switchCity.ToolTip="Moves to another server in "+S(state,"city","the city you are in")+". The connection drops for a few seconds.";
  dns.Visibility=installingNow?Visibility.Collapsed:Visibility.Visible;
  bool filtered=S(policy,"only")!="" || S(policy,"exclude")!="",pinned=S(policy,"relay")!="";
  filterNote.Text=LastProfile()!=""?"":pinned?"Entry server "+S(policy,"relay")+" is still chosen. Restore defaults on the Firewall page to let Obscura pick.":filtered?"Blocked first-hop countries from the Firewall page still apply.":"";
  filterNote.Visibility=filterNote.Text==""?Visibility.Collapsed:Visibility.Visible;
  UpdateFavourites();
  UpdateMap();UpdateHare();
 }
}
