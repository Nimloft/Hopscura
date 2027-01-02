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

partial class Desktop {
 const string HK=@"Software\Hopscura", Profiles=HK+@"\Profiles", OldHK=@"Software\ObscuraTool";
 const string Job="Hopscura";
 const string Accent="#FF8A5C", Peach="#FFF4D9", Good="#FFF4D9", Muted="#A8A29A", White="#F5F1EA", Amber="#FFC94A";
 static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
 // The numbers stay as they are. 3 was the speed page, which is part of Tests now, and 4 the route history, which is part of History.
 static readonly string[] Pages={"Overview","Profiles","Networks","Speed","Routes","Kill switch","App","DNS","Programs and times","Tests","History","Welcome","Obscura","Backup and help"};
 // The places at the top. One with several pages shows them as tabs.
 static readonly string[] PlaceNames={"Overview","Profiles","Protection","Activity","Settings"},PlaceHints={"Your connection","Routes saved under a name, and when each is used: programs, schedules and networks","Kill switch, entry servers and DNS","Latency, what happened, and tests of privacy, sites and speed","The app, Obscura, backup and help"};
 static readonly int[][] Groups={new[]{0},new[]{1,AutoPage,2},new[]{5,DnsPage},new[]{ActivityPage,CheckPage},new[]{6,ObscuraPage,BackupPage}};
 static readonly int[] NavOrder=Groups.SelectMany(g=>g).ToArray();
 static int GroupOf(int page){return Array.FindIndex(Groups,g=>g.Contains(page));}
 // As the top and tabs name it, such as "Protection → Kill switch".
 static string PathOf(int page){int g=GroupOf(page);return g<0 || Pages[page]==PlaceNames[g]?Pages[page]:PlaceNames[g]+" → "+Pages[page];}
 static readonly string[] Icons={"\U000F0274","\U000F02A4","\U000F0544","\U000F0EC4","\U000F0270","\U000F041C","\U000F0404","\U000F0254","\U000F0168","\U000F16C8","\U000F00C4","\U000F0274"};
 const string AnyExit="Exit outside my country";
 static readonly string[] Modes={"Abroad","Exclude","International","Local","Countries"};
 Window window;
 StackPanel content;
 TextBlock notice;
 Button setup;
 readonly Button[] places=new Button[Groups.Length];int tabsFor=-1;
 int page=-1;
 Map state=new Map(),status=new Map(),policy=new Map();
 bool ready,busy,installing,waiting,exiting,cancelling,testing,disconnecting;
 string lastAction="";
 Editor editor;
 bool preview=false;
 long lastMonitor,requested,feedbackUntil,lastStatus;
 void Tick(){
  if(preview)return;
  Forget();
  CheckForUpdate();
  setup.Content=SetupState;setup.Visibility=ready || page==0 || page==WelcomePage?Visibility.Collapsed:Visibility.Visible;
  if(!ready && !installing && Now-lastMonitor>15000){lastMonitor=Now;ready=Current();}
  if(ready && Now-lastMonitor>5000){
   lastMonitor=Now;File.WriteAllText(F("heartbeat"),Now.ToString());
   if(Now-Num(Read("state.json"),"time")>15000)StartHelper(true);
  }
  var m=Read("state.json");
  if(Now-Num(m,"time")<13000)state=m;
  else if(Now-Num(state,"time")>13000)state=new Map();
  policy=Parse((string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+HK,"RelayPolicy",""));
  busy=Running() || (requested>0 && Now-requested<3500 && Num(RunInfo(),"time")<requested);stageNow=null;
  FollowRun(Num(RunInfo(),"time"),S(RunInfo(),"action"));
  if(waiting && !File.Exists(F("request.json")))waiting=false;
  if(waiting && Now-requested>15000){waiting=expecting=false;File.Delete(F("request.json"));Note((Os.Win?"Windows did not start the VPN task. Try again, or restart the PC if it keeps happening.":"The VPN task did not start. Try again."),true);}
  if(!busy)cancelling=false;
  ForgetKill();
  disconnecting=EndsOff();
  var st=Read("status.json");
  if(Num(st,"time")>lastStatus && Num(st,"time")>=requested && Now-Num(st,"time")<30000){
   status=st;lastStatus=Num(st,"time");
   string stage=S(st,"stage");
   string msg=S(st,"text",stage=="connected"?(Yes(st,"entry")?"Entry server is now "+S(st,"relayCity",S(st,"relay"))+". Your exit is the same":Yes(st,"stayed")?"The site loads through the exit you have":Yes(st,"site")?"The site loads through "+S(st,"city")+". You are connected there now":"Connected to "+S(st,"city")):stage=="disconnected"?Num(st,"minutes")>0?"The VPN is paused for "+PauseTime((int)Num(st,"minutes")):"VPN is off":stage=="cancelled"?CancelledText(st):StageText());
   if(stage=="leak"){KeepPrivacy(st);msg=Verdict(Privacy(st))+".";}
   if(stage=="killswitch" && page==0)UpdateOverview();
   bool killFailed=stage=="connected" && S(st,"killError")!="";
   if(killFailed)msg+=", but the kill switch did not start. "+S(st,"killError");
   bool dnsFailed=S(st,"dnsError")!="";
   if(dnsFailed)msg+=", but its DNS was not applied. "+S(st,"dnsError");
   Note(msg,stage=="error" || dnsFailed || killFailed || (stage=="dns" && !Yes(st,"ok")));
   ObscuraDone(st);SignOpen(st);SiteDone(st);
   if(stage=="dns" && page==DnsPage && S(st,"mode")=="speed"){FillSpeed();ShowSpeedRows();}
   if((stage=="firewall" || stage=="killswitch") && page==5){bool shown=stage=="firewall" || entryServers.Shown;Open(5);entryServers.Show(shown);}   // What was asked for is in there.
   if((stage=="connected" || stage=="speed") && page==CheckPage)FillMeasured();
   if((stage=="leak" || lastAction=="privacy") && page==CheckPage)FillPrivacy();
  }
  ShowNotice();
  Safe(ConnectOnStart);
  if(Seen)UpdatePage();
  if(page==WelcomePage && step==0 && ready!=welcomeReady){welcomeReady=ready;Open(WelcomePage);}
  RunTasks();UpdateMini();
  Alert();ShowOffer();PauseSoon();TellDone();SignTell();
  UpdateTray();UpdateBar();
  UpdateHare();
 }
 // What is going on, unless an answer to the last press is still there.
 void ShowNotice(){
  if(Now>feedbackUntil && !preview){
   notice.Foreground=B(Muted);
   // Overview says these in large letters already.
   Say(page==0 && (Outdated || !ready || busy || state.Count==0)?"":Outdated?"Helper update pending   ·   Your settings and profiles are still here.":!ready?"Setup pending   ·   You can create profiles now.":busy?StageText():
    Held && page!=0?"The VPN is down. Obscura keeps trying to reconnect.":
    S(state,"blocked")!=""?"Disconnected by strict mode: a hop was in the wrong country. "+S(state,"blocked"):
    DnsProblem!=""?DnsProblem:
    S(state,"autoNote")!="" && Now-Num(state,"autoNoteAt")<60000?S(state,"autoNote"):
    state.Count==0?"Waiting for the background monitor…":EndsSoon(ObscuraNow,DateTime.Now)!=""?EndsSoon(ObscuraNow,DateTime.Now)+" Manage it in the Obscura app.":FooterText(),Held || S(state,"blocked")!="" || DnsProblem!="");
   dot.Background=B(Held || DnsProblem!="" || S(state,"blocked")!="" || S(state,"health")=="slow"?Amber:S(state,"state")=="connected"?"#FF6A33":"#45413D");
  }
 }
 // For a moment after its last word, a job still counts as running. That gives the monitor time to follow.
 bool Ended {get{return busy && new[]{"connected","disconnected","cancelled","error"}.Contains(S(Stage(),"stage"));}}
 bool Stoppable {get{return !cancelling && !disconnecting && !Ended && !Yes(Stage(),"back");}}
 bool EndsOff(){return busy && (S(Stage(),"stage")=="disconnecting" || S(Stage(),"stage")=="disconnected" || (Stage().Count==0 && lastAction=="disconnect" && Now-requested<20000));}
 // Nobody is looking while the window is in the tray or minimised. It is brought up to date as it returns.
 bool Seen {get{return window.IsVisible && window.WindowState!=WindowState.Minimized;}}
 void UpdatePage(){
  UpdateBar();
  if(page==0)UpdateOverview();
  if(page==1){AutoSave();ShowInUse();UpdateExtras();}
  if(page==CheckPage && benchmarkStep!=null){
   bool running=busy && (!Quiet || lastAction=="speed") && !disconnecting;
   benchmarkStep.Text=running?StageText():"";benchmarkBar.Visibility=benchmarkStep.Visibility=running?Visibility.Visible:Visibility.Collapsed;
   if(running)Glide(benchmarkFill,benchmarkBar.Width*StageDone(),S(Stage(),"stage")=="connecting");else ResetBar(benchmarkFill);runBenchmark.IsEnabled=!busy;runSpeed.IsEnabled=!busy && ready && S(state,"state")=="connected";
   if(mineServer!=S(state,"server"))ShowSpeed();UpdateSpeedGo();
  }
  if(page==6)ShowLimit();
  if(page==ObscuraPage)UpdateObscura();
  if(page==DnsPage)UpdateDns();
  if(page==5)UpdateKill();
  if(page==CheckPage)UpdateChecks();
  if(page==ActivityPage){UpdateActivity();if(Num(state,"sampleAt")!=historyTime)UpdateHistory();}
  if(page==AutoPage)UpdateRotation();
  if(page==2)UpdateGuard();
  if(page==2 && networkLabel!=null){networkLabel.Text=S(state,"network")==""?"Waiting for a network…":S(state,"network");UpdateGuard();}
 }
 string NextLine(){return NextUp(SchedulesIn(Value("Schedules")),Num(state,"rotateAt"),DateTime.Now);}
 string FooterText(){
  string phase=S(state,"state"),network=S(state,"network"),next=NextLine();
  if(page==0)return "";
  return (phase=="disconnected" || phase=="connected" || Held?"":(phase==""?"Monitor active":char.ToUpperInvariant(phase[0])+phase.Substring(1))+"   ·   ")+(network==""?"No network":"Network: "+network)+(next==""?"":"   ·   "+next);
 }
 // False when the person chose to stay with unsaved changes.
 bool Open(int index){
  if(!MayLeave())return false;
  bool inside=content.IsKeyboardFocusWithin;
  // A page that is made again, such as after removing something from a list, stays where it was.
  double stay=index==page && editor==null?Find<ScrollViewer>("Scroll").VerticalOffset:0;
  if(dropped!=null && (index!=page || !dropped.Keys.Select(Value).SequenceEqual(dropped.After)))dropped=null;
  undoDrop=null;editor=null;benchmarkStep=null;latencyBars=null;killBox=null;trust=null;speedGo.Clear();map=null;hareRun=null;privacyRows=null;privacyRun=siteRun=null;rotateNext=null;
  Find<StackPanel>("PageActions").Children.Clear();
  page=index;setup.Content=SetupState;setup.Visibility=ready || preview || index==0 || index==WelcomePage?Visibility.Collapsed:Visibility.Visible;content.Children.Clear();Find<ScrollViewer>("Scroll").ScrollToTop();
  int group=GroupOf(index);Find<TextBlock>("TitleText").Text=group<0?Pages[index]:PlaceNames[group];
  for(int i=0;i<places.Length;i++){places[i].Tag=i==group?"on":null;places[i].FontWeight=i==group?FontWeights.SemiBold:FontWeight.Medium;}
  // Overview has the whole width, for the map.
  Find<DockPanel>("Heading").IsVisible=index!=0;Find<Grid>("Around").Margin=index==0?new Thickness(0):new Thickness(36,0,36,15);content.MaxWidth=index==0?double.PositiveInfinity:PageWidth;
  ShowTabs(group,index);PlaceNotice();ShowNotice();
  switch(index){case 0:Overview();break;case 1:ProfileList();break;case 2:Networks();break;case 5:Firewall();break;case 6:Settings();break;case DnsPage:DnsView();break;case AutoPage:AutomationView();break;case CheckPage:ChecksView();break;case ActivityPage:ActivityView();break;case ObscuraPage:ObscuraCard();break;case BackupPage:ToolCards();break;case WelcomePage:WelcomeView();break;}
  UpdateBar();
  if(stay>0){content.UpdateLayout();Find<ScrollViewer>("Scroll").UpdateLayout();Find<ScrollViewer>("Scroll").ScrollToVerticalOffset(stay);}
  if(inside)IntoPage();
  return true;
 }
 // Made again only for another place, so a tab keeps the keyboard focus.
 void ShowTabs(int group,int index){
  var strip=Find<StackPanel>("Tabs");
  if(group!=tabsFor){
   tabsFor=group;strip.Children.Clear();
   if(group>=0 && Groups[group].Length>1)foreach(int i in Groups[group]){int target=i;var b=Btn(strip,Pages[i],()=>Open(target));b.Style=(Style)window.FindResource("TabItem");b.Margin=new Thickness(0,0,26,0);b.DataContext=target;}
   strip.Visibility=strip.Children.Count==0?Visibility.Collapsed:Visibility.Visible;
  }
  foreach(Button b in strip.Children){bool here=(int)b.DataContext==index;b.Tag=here?"on":null;b.Foreground=B(here?White:Muted);AutomationProperties.SetItemStatus(b,here?"Selected":"");}
 }
 TextBlock link,relay,exit,latency,verdict,networkLabel,trustedLabel,connectionDetail;
 TextBlock networkStatus,latencyNote,healthReason,limitExample;
 ComboBox slowLevel;
 Button toggle,switchRoute,addFavourite,runBenchmark,runSpeed;
 bool welcomeReady;
 TextBlock benchmarkStep,filterNote;DockPanel filterRow;
 Border progress,progressFill,benchmarkBar,benchmarkFill;
 Cells favouriteList;
 string favouriteLook;
 ComboBox selected;
 long historyTime;
 void Restore(){
  if(mini!=null)mini.Hide();
  window.Show();if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;window.Activate();
 }


}
