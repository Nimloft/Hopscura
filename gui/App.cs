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

[assembly:AssemblyVersion("1.6.0.0")]
[assembly:AssemblyProduct("Hopscura")]
[assembly:AssemblyTitle("Hopscura")]
[assembly:AssemblyDescription("Independent companion for Obscura VPN")]
[assembly:AssemblyCompany("Nimloft")]
partial class Desktop {
 const string HK=@"Software\Hopscura", Profiles=HK+@"\Profiles", OldHK=@"Software\ObscuraTool";
 const string Job="Hopscura";
 const string Accent="#FF7745", Peach="#FFC7B2", Good="#91DDB1", Muted="#B5B2B4", White="#F8F7F6", Amber="#FFC281";
 readonly string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Hopscura");
 readonly string bundle=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"com.nimloft.obscura.sdPlugin","elevated");
 readonly string installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"Hopscura");
 static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
 static readonly string[] Pages={"Overview","Profiles","Networks","Speed","Route history","Firewall","App","DNS","Automation","Checks","Timeline","Welcome","Obscura","Backup and help"};
 // The sidebar's places. One with several pages shows them as tabs.
 static readonly string[] PlaceNames={"Overview","Profiles","Protection","Activity","Settings"},PlaceHints={"Your connection","Profiles, networks and automation","DNS, firewall and checks","Route history, timeline and speed","The app, Obscura, backup and help"};
 static readonly int[][] Groups={new[]{0},new[]{1,2,AutoPage},new[]{DnsPage,5,CheckPage},new[]{4,ActivityPage,3},new[]{6,ObscuraPage,BackupPage}};
 static readonly int[] NavOrder=Groups.SelectMany(g=>g).ToArray();
 static int GroupOf(int page){return Array.FindIndex(Groups,g=>g.Contains(page));}
 // As the sidebar and tabs name it, such as "Protection → Firewall".
 static string PathOf(int page){int g=GroupOf(page);return g<0 || Pages[page]==PlaceNames[g]?Pages[page]:PlaceNames[g]+" → "+Pages[page];}
 static readonly string[] Icons={"\uE80F","\uE8F1","\uE701","\uE9D9","\uE81C","\uEA18","\uE713","\uE774","\uE823","\uE9D5","\uE787","\uE80F"};
 const string AnyExit="Fastest outside my country";
 static readonly string[] Modes={"Abroad","Exclude","International","Local","Countries"};
 Window window;
 StackPanel content;
 TextBlock notice;
 Button setup,cancel;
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
  setup.Visibility=ready || page==0 || page==WelcomePage?Visibility.Collapsed:Visibility.Visible;
  if(!ready && !installing && Now-lastMonitor>15000){lastMonitor=Now;ready=Current();}
  if(ready && Now-lastMonitor>5000){
   lastMonitor=Now;File.WriteAllText(F("heartbeat"),Now.ToString());
   if(Now-Num(Read("state.json"),"time")>15000)Hidden("schtasks.exe","/Run /TN \""+Job+" Monitor\"").Dispose();
  }
  var m=Read("state.json");
  if(Now-Num(m,"time")<13000)state=m;
  else if(Now-Num(state,"time")>13000)state=new Map();
  policy=Parse((string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\"+HK,"RelayPolicy",""));
  busy=Running() || (requested>0 && Now-requested<3500 && Num(RunInfo(),"time")<requested);stageNow=null;
  FollowRun(Num(RunInfo(),"time"),S(RunInfo(),"action"));
  if(waiting && !File.Exists(F("request.json")))waiting=false;
  if(waiting && Now-requested>15000){waiting=expecting=false;File.Delete(F("request.json"));Note("Windows did not start the VPN task. Try again, or restart the PC if it keeps happening.",true);}
  if(!busy)cancelling=false;
  ForgetKill();
  disconnecting=EndsOff();
  cancel.Visibility=busy && !disconnecting && !Ended && !Yes(Stage(),"back") && page!=0?Visibility.Visible:Visibility.Collapsed;
  var st=Read("status.json");
  if(Num(st,"time")>lastStatus && Num(st,"time")>=requested && Now-Num(st,"time")<30000){
   status=st;lastStatus=Num(st,"time");
   string stage=S(st,"stage");
   string msg=S(st,"text",stage=="connected"?(Yes(st,"entry")?"Now entering through "+S(st,"relayCity",S(st,"relay"))+". Your exit is the same":"Connected to "+S(st,"city")):stage=="disconnected"?"Disconnected":stage=="cancelled"?CancelledText(st):StageText());
   if(stage=="leak"){KeepPrivacy(st);msg=Verdict(Privacy(st))+".";}
   if(stage=="killswitch" && page==0)UpdateOverview();
   bool killFailed=stage=="connected" && S(st,"killError")!="";
   if(killFailed)msg+=", but the kill switch did not start. "+S(st,"killError");
   bool dnsFailed=S(st,"dnsError")!="";
   if(dnsFailed)msg+=", but its DNS was not applied. "+S(st,"dnsError");
   Note(msg,stage=="error" || dnsFailed || killFailed || (stage=="dns" && !Yes(st,"ok")));
   ObscuraDone(st);
   if(stage=="dns" && page==DnsPage && S(st,"mode")=="speed"){FillSpeed();ShowSpeedRows();}
   if((stage=="firewall" || stage=="killswitch") && page==5)Open(5);
   if((stage=="connected" || stage=="speed") && page==3)Open(3);
   if((stage=="leak" || lastAction=="privacy") && page==CheckPage)FillPrivacy();
  }
  if(Now>feedbackUntil){
   notice.Foreground=B(Muted);
   notice.Text=!ready?"Setup pending   ·   You can create profiles now.":busy?StageText():
    Held?"The kill switch is blocking the internet until the VPN is back.":
    S(state,"blocked")!=""?"Disconnected by strict mode: a hop was in the wrong country. "+S(state,"blocked"):
    DnsProblem!=""?DnsProblem:
    S(state,"autoNote")!="" && Now-Num(state,"autoNoteAt")<60000?S(state,"autoNote"):
    state.Count==0?"Waiting for the background monitor…":EndsSoon(ObscuraNow,DateTime.Now)!=""?EndsSoon(ObscuraNow,DateTime.Now)+" Manage it in the Obscura app.":FooterText();
   Find<System.Windows.Shapes.Ellipse>("FooterDot").Fill=B(Held || DnsProblem!="" || S(state,"blocked")!="" || S(state,"health")=="slow"?Amber:S(state,"state")=="connected"?Good:"#7C787A");
  }
  Safe(ConnectOnStart);
  if(Seen)UpdatePage();
  if(page==WelcomePage && step==0 && ready!=welcomeReady){welcomeReady=ready;Open(WelcomePage);}
  RunTasks();UpdateMini();
  Alert();ShowOffer();
  UpdateTray();
  UpdateHare();
 }
 // For a moment after its last word, a job still counts as running. That gives the monitor time to follow.
 bool Ended {get{return busy && new[]{"connected","disconnected","cancelled","error"}.Contains(S(Stage(),"stage"));}}
 bool Stoppable {get{return !cancelling && !disconnecting && !Ended && !Yes(Stage(),"back");}}
 bool EndsOff(){return busy && (S(Stage(),"stage")=="disconnecting" || S(Stage(),"stage")=="disconnected" || (Stage().Count==0 && lastAction=="disconnect" && Now-requested<20000));}
 // Nobody is looking while the window is in the tray or minimised. It is brought up to date as it returns.
 bool Seen {get{return window.IsVisible && window.WindowState!=WindowState.Minimized;}}
 void UpdatePage(){
  if(page==0)UpdateOverview();
  if(page==1){AutoSave();ShowInUse();UpdateExtras();}
  if(page==3 && benchmarkStep!=null){
   bool running=busy && (!Quiet || lastAction=="speed") && !disconnecting;
   benchmarkStep.Text=running?StageText():"";benchmarkBar.Visibility=benchmarkStep.Visibility=running?Visibility.Visible:Visibility.Collapsed;
   if(running)Glide(benchmarkFill,benchmarkBar.Width*StageDone(),S(Stage(),"stage")=="connecting");else ResetBar(benchmarkFill);runBenchmark.IsEnabled=!busy;runSpeed.IsEnabled=!busy && ready && S(state,"state")=="connected";
   if(mineServer!=S(state,"server"))ShowSpeed();
  }
  if(page==6)ShowLimit();
  if(page==ObscuraPage)UpdateObscura();
  if(page==DnsPage)UpdateDns();
  if(page==5)UpdateKill();
  if(page==CheckPage)UpdateChecks();
  if(page==ActivityPage)UpdateActivity();
  if(page==AutoPage)UpdateRotation();
  if(page==2)UpdateGuard();
  if(page==2 && networkLabel!=null)networkLabel.Text=S(state,"network")==""?"Waiting for a network…":S(state,"network");
  if(page==4 && Num(state,"sampleAt")!=historyTime)UpdateHistory();
 }
 string FooterText(){
  string phase=S(state,"state"),network=S(state,"network"),next=phase=="disconnected"?NextRun(SchedulesIn(Value("Schedules")),DateTime.Now):"";
  // Overview says in large letters that it is disconnected.
  return (phase=="disconnected" && page==0?"":(phase==""?"Monitor active":char.ToUpperInvariant(phase[0])+phase.Substring(1))+"   ·   ")+(network==""?"No network":"Network: "+network)+(next==""?"":"   ·   "+next);
 }
 // False when the person chose to stay with unsaved changes.
 bool Open(int index){
  if(!MayLeave())return false;
  bool inside=content.IsKeyboardFocusWithin;
  editor=null;benchmarkStep=null;latencyBars=null;killBox=null;trust=null;map=null;hareRun=null;privacyRows=null;privacyRun=siteRun=null;rotateNext=null;
  Find<StackPanel>("PageActions").Children.Clear();
  currentHero=null;
  page=index;setup.Visibility=ready || preview || index==0 || index==WelcomePage?Visibility.Collapsed:Visibility.Visible;content.Children.Clear();Find<ScrollViewer>("Scroll").ScrollToTop();
  int group=GroupOf(index);Find<TextBlock>("TitleText").Text=group<0?Pages[index]:PlaceNames[group];
  for(int i=0;i<places.Length;i++){places[i].Tag=i==group?"on":null;places[i].Foreground=B(i==group?Accent:Muted);}
  ShowTabs(group,index);
  switch(index){case 0:Overview();break;case 1:ProfileList();break;case 2:Networks();break;case 3:Benchmarks();break;case 4:History();break;case 5:Firewall();break;case 6:Settings();break;case DnsPage:DnsView();break;case AutoPage:AutomationView();break;case CheckPage:ChecksView();break;case ActivityPage:ActivityView();break;case ObscuraPage:ObscuraCard();break;case BackupPage:ToolCards();break;case WelcomePage:WelcomeView();break;}
  if(inside)IntoPage();
  return true;
 }
 // Made again only for another place, so a tab keeps the keyboard focus.
 void ShowTabs(int group,int index){
  var strip=Find<StackPanel>("Tabs");
  if(group!=tabsFor){
   tabsFor=group;strip.Children.Clear();
   if(group>=0 && Groups[group].Length>1)foreach(int i in Groups[group]){int target=i;var b=Btn(strip,Pages[i],()=>Open(target));b.Style=(Style)window.FindResource("TabItem");b.Margin=new Thickness(0,0,24,0);b.DataContext=target;}
   ((FrameworkElement)strip.Parent).Visibility=strip.Children.Count==0?Visibility.Collapsed:Visibility.Visible;
  }
  foreach(Button b in strip.Children){bool here=(int)b.DataContext==index;b.Tag=here?"on":null;b.Foreground=B(here?White:Muted);System.Windows.Automation.AutomationProperties.SetItemStatus(b,here?"Selected":"");}
 }
 TextBlock link,relay,exit,relayId,exitId,relayMore,exitMore,transport,latency,verdict,networkLabel,connectionDetail,relayCode,exitCode;
 StackPanel routeStats;
 TextBlock networkStatus,latencyNote,portNote,healthReason,limitExample;
 StackPanel chips;Button dnsChip;DockPanel advice;
 TextBox slowPercent,slowExtra;
 StackPanel latencyColumn;
 Button toggle,switchRoute,switchCity,dns,addFavourite,runBenchmark,runSpeed;
 bool welcomeReady;
 TextBlock benchmarkStep,filterNote;
 Border progress,progressFill,benchmarkBar,benchmarkFill;
 StackPanel favouriteList;
 string favouriteLook;
 ComboBox selected;
 long historyTime;
 void Restore(){
  if(mini!=null)mini.Hide();
  window.Show();if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;window.Activate();
 }
 [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
 static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
 void Build(){
  using(var xaml=Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))window=shared=ReadWindow(xaml);
  window.SizeChanged+=ResizeHero;
  window.SourceInitialized+=(o,e)=>TitleBar();
  window.PreviewKeyDown+=(o,e)=>{if(e.Key==System.Windows.Input.Key.K && System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control){e.Handled=true;Safe(Search);}else if(OnKey(e.Key,System.Windows.Input.Keyboard.Modifiers,true))e.Handled=true;};
  window.KeyDown+=(o,e)=>{if(OnKey(e.Key,System.Windows.Input.Keyboard.Modifiers,false))e.Handled=true;};
  Find<Button>("Search").Click+=(o,e)=>Safe(Search);
  content=Find<StackPanel>("ContentArea");notice=Find<TextBlock>("Notice");setup=Find<Button>("Setup");cancel=Find<Button>("Cancel");
  using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("brand.png")){
   var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();
   Find<Image>("Brand").Source=bitmap;
  }
  var nav=Find<StackPanel>("Nav");
  for(int i=0;i<Groups.Length;i++){
   int target=Groups[i][0];
   var btn=Btn(nav,"",()=>Open(target));places[i]=btn;btn.ToolTip=PlaceHints[i]+" (Ctrl+"+(i+1)+")";btn.Style=(Style)window.FindResource("NavItem");
   btn.HorizontalContentAlignment=HorizontalAlignment.Left;btn.Padding=new Thickness(13,8,10,8);Named(btn,PlaceNames[i]);btn.Margin=new Thickness(0,0,0,4);
   var line=new StackPanel{Orientation=Orientation.Horizontal};
   var icon=Text(line,Icons[target==DnsPage?5:target],16,Muted);icon.FontFamily=Glyphs;icon.Margin=new Thickness(0,0,12,0);
   icon.SetBinding(TextBlock.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){Source=btn});
   var caption=Text(line,PlaceNames[i],14,White,true);caption.SetBinding(TextBlock.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){Source=btn});
   btn.Content=line;
  }
  setup.Click+=(o,e)=>Safe(Install);
  Find<Button>("Update").Click+=(o,e)=>Safe(()=>{using(Process.Start("https://github.com/"+Releases)){}});
  Find<System.Windows.Documents.Hyperlink>("Website").Click+=(o,e)=>Safe(()=>{using(Process.Start("https://nimloft.com/")){}});
  cancel.Click+=(o,e)=>Safe(CancelJob);
 }
 void Run(bool hidden){
  var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};MoveOldData();Directory.CreateDirectory(dir);
  // Windows notes which code a start needs, and gets it ready in the background next time. Pages then open sooner.
  System.Runtime.ProfileOptimization.SetProfileRoot(dir);System.Runtime.ProfileOptimization.StartProfile("startup.profile");Build();
  app.Resources.Add(typeof(ToolTip),window.Resources[typeof(ToolTip)]);
  ApplyLook();WatchLook(app);PlaceWindow();
  ready=Current();
  BuildTray();ReadBunny();
  Safe(()=>{var taken=ApplyShortcuts();if(taken.Count>0)Note(string.Join(" and ",taken)+(taken.Count>1?" are":" is")+" used by another program. Change it under "+PathOf(6)+".",true);});
  // The folder may have moved since this was turned on.
  if(StartsWithWindows())StartWithWindows(true);
  Find<Button>("Tray").Click+=(o,e)=>window.Hide();Find<Button>("Mini").Click+=(o,e)=>Safe(()=>ShowMini(true));
  var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
  timer.Tick+=(o,e)=>{if(!Resting())Safe(Tick);};WatchFiles();
  window.IsVisibleChanged+=(o,e)=>{if(Seen)Safe(UpdatePage);else Leaving();};window.StateChanged+=(o,e)=>{if(Seen)Safe(UpdatePage);else Leaving();};
  app.SessionEnding+=(o,e)=>exiting=true;                // Never hold up a shutdown.
  window.Closing+=(o,e)=>{
   Safe(KeepPlace);
   if(exiting)return;
   if(Value("CloseToTray")=="1"){e.Cancel=true;window.Hide();return;}
   bool leave=false;Safe(()=>leave=MayLeave());e.Cancel=!leave;exiting=leave;
  };
  app.Exit+=(o,e)=>{timer.Stop();if(watcher!=null)watcher.Dispose();tray.Visible=false;tray.Dispose();};
  // Opening Hopscura again shows this window instead of starting a second copy.
  ThreadPool.RegisterWaitForSingleObject(show,(o,late)=>window.Dispatcher.BeginInvoke(new Action(Restore)),null,-1,false);
  welcomeReady=ready;
  if(Value("ConnectOnStart")=="1")startUntil=Now+180000;       // Wi-Fi can take a while after signing in.
  Open(!hidden && FirstRun()?WelcomePage:0);Safe(Tick);timer.Start();app.MainWindow=window;
  if(hidden)app.Run();else app.Run(window);
 }
 static EventWaitHandle show;
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern bool AllowSetForegroundWindow(int process);
 [STAThread] static void Main(string[] args){
#if PREVIEW
  new Desktop().Render();
#else
  bool hidden=args.Contains("--tray"),first;
  show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Nimloft.Hopscura.Show",out first);
  if(!first){if(!hidden){AllowSetForegroundWindow(-1);show.Set();}return;}
  try{new Desktop().Run(hidden);}catch(Exception e){MessageBox.Show(e.Message,"Hopscura");}
#endif
 }
}
