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

// The background helper: installing it, sending it work and showing progress.
partial class Desktop {
 bool Current(){
  try{
   // The app and the plugin share the helper. Keep one installed by a newer version of either.
   var mine=HelperVersion(bundle);var theirs=HelperVersion(installed);
   if(mine!=null && theirs!=null && theirs>mine)return true;
   return new[]{"run.ps1","Hopscura.cmd","DnsRelay.cs","DnsProxy.cs"}.All(n=>File.ReadAllBytes(Path.Combine(bundle,n)).SequenceEqual(File.ReadAllBytes(Path.Combine(installed,n))));}
  catch{return false;}
 }
 static Version HelperVersion(string folder){
  var m=Regex.Match(File.ReadAllText(Path.Combine(folder,"run.ps1")),@"Helper version: (\d+\.\d+\.\d+)");
  return m.Success?new Version(m.Groups[1].Value):null;
 }
 // Asks GitHub for the latest release when the app opens and once a day after that. It only tells the user.
 const string Releases="Nimloft/Hopscura/releases/latest";
 long nextUpdateCheck;
 static string NewerRelease(string json,Version current){
  var m=Regex.Match(S(Parse(json),"tag_name"),@"^v?(\d+\.\d+\.\d+)$");
  if(!m.Success)return null;
  return new Version(m.Groups[1].Value)>new Version(current.Major,current.Minor,current.Build)?m.Groups[1].Value:null;
 }
 void CheckForUpdate(){
  if(preview || Value("CheckUpdates")=="0" || Now<nextUpdateCheck)return;
  nextUpdateCheck=Now+3600000;                           // Without an answer, ask again in an hour.
  var current=Assembly.GetExecutingAssembly().GetName().Version;
  Task.Run(()=>{
   string found=null;bool answered=false;
   try{
    ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
    using(var web=new WebClient()){
     web.Headers["User-Agent"]="Hopscura";web.Headers["Accept"]="application/vnd.github+json";
     found=NewerRelease(web.DownloadString("https://api.github.com/repos/"+Releases),current);answered=true;
    }
   }catch{}
   if(!answered)return;
   window.Dispatcher.BeginInvoke(new Action(()=>{
    nextUpdateCheck=Now+86400000;if(found==null)return;
    var button=Find<Button>("Update");button.Content="Get version "+found;button.Visibility=Visibility.Visible;
   }));
  });
 }
 static Process Hidden(string exe,string args){
  return Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,exe),args){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden});
 }
 void Install(){
  if(installing || busy)return;
  var script=Path.Combine(bundle,"setup.ps1");
  if(!File.Exists(script))throw new Exception("Keep the plugin folder beside Hopscura.exe.");
  Directory.CreateDirectory(dir);
  Elevate("-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+script+"\" -Source \""+bundle+"\"",ok=>{
   ready=ok && Current();
   Note(ready?"Background helper ready.":"Setup did not finish.",!ready);
  });
 }
 // One Windows prompt. Throws when the user declines it. "done" gets true when the script succeeded.
 void Elevate(string arguments,Action<bool> done){
  if(installing)throw new Exception("Wait for the current task to finish.");
  var process=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),arguments){
   UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden});
  installing=true;
  setup.IsEnabled=false;
  var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
  timer.Tick+=(o,e)=>{if(!process.HasExited)return;timer.Stop();installing=false;setup.IsEnabled=true;lastMonitor=0;
   bool ok=process.ExitCode==0;process.Dispose();Safe(()=>done(ok));};
  timer.Start();
 }
 // Before a question too, so nobody answers one for nothing.
 void MustBeFree(){
  if(preview)return;
  if(!ready)throw new Exception("Set up the background helper first.");
  if(busy || installing || Running() || Now-requested<2000)throw new Exception("A VPN task is already running.");
 }
 void Send(Map req){
  if(preview)return;
  MustBeFree();
  req["origin"]="desktop";
  var path=F("request.json");
  // A request nobody picked up would block every later one.
  if(File.Exists(path) && Math.Abs((DateTime.UtcNow-File.GetLastWriteTimeUtc(path)).TotalSeconds)>20)File.Delete(path);
  File.Delete(F("cancel"));
  if(File.Exists(path))throw new Exception("Another VPN task is starting. Try again in a moment.");
  using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  using(var writer=new StreamWriter(stream)){writer.Write(Json.Serialize(req));}
  requested=Now;busy=true;waiting=true;expecting=true;foreign=false;cancelling=false;Forget();
  lastAction=S(req,"action");
  testing=S(req,"method")=="compare" || S(req,"method")=="test" || Yes(Profile(S(req,"profile")),"test");
  disconnecting=EndsOff();
  try{
   using(var task=Hidden("schtasks.exe","/Run /TN \""+Job+"\"")){
    if(task.WaitForExit(1500) && task.ExitCode!=0)throw new Exception("Unable to start the VPN task. Run setup again.");
   }
  }catch{busy=false;ready=false;waiting=expecting=false;File.Delete(path);throw;}
  Note(lastAction=="disconnect"?"Disconnecting…":lastAction=="privacy"?"Checking your privacy…":lastAction=="speed"?"Testing the speed of this exit…":lastAction=="entry"?"Finding a new entry server…":lastAction=="firewall"?"Checking the firewall…":lastAction=="killswitch"?"Changing the kill switch…":lastAction=="obscura"?"Changing Obscura…":lastAction=="dns"?(S(req,"mode")=="speed"?"Testing DNS providers…":"Changing DNS…"):"Connecting…");
  if(page==0)UpdateOverview();
 }
 void CancelJob(){File.WriteAllText(F("cancel"),"");cancelling=true;Note("Cancelling. This waits for the current step.");}

 // What this window asked for last says nothing about a task that a key, a schedule or a linked network started.
 // The helper writes down what each task was asked to do, a moment after it starts.
 long runSeen;bool expecting,foreign;
 void FollowRun(long run,string action){
  if(run!=runSeen && !(expecting && run<requested)){      // A new one, and not while ours still has to start.
   foreign=!expecting;if(foreign)testing=false;
   runSeen=run;expecting=false;
  }
  if(foreign && !expecting)lastAction=action;
 }
 static string Doing(string action,string mode){
  switch(action){
   case "disconnect":return "Disconnecting…";case "privacy":return "Checking your privacy…";case "speed":return "Testing the speed of this exit…";
   case "entry":return "Finding a new entry server…";case "firewall":return "Checking the firewall…";case "killswitch":return "Changing the kill switch…";
   case "obscura":return "Changing Obscura…";case "dns":return mode=="speed"?"Testing DNS providers…":"Changing DNS…";
  }
  return "Starting";
 }
 // What the running task is doing, whoever started it: this window, a key or a linked network.
 // Read once per look. One look asks for it many times.
 Map stageNow,runNow;
 void Forget(){stageNow=runNow=null;}
 Map RunInfo(){return runNow??(runNow=Read("run.json"));}
 Map Stage(){
  if(stageNow!=null)return stageNow;
  var run=RunInfo();var st=Read("status.json");
  return stageNow=busy && Num(st,"time")>=Num(run,"time")-1000 && Num(st,"time")>=requested-1000?st:new Map();
 }
 bool Quiet {get{return (foreign || (requested>0 && Num(RunInfo(),"time")<requested+60000)) && (lastAction=="privacy" || lastAction=="firewall" || lastAction=="dns" || lastAction=="killswitch" || lastAction=="obscura" || lastAction=="speed") && (Stage().Count<3 || S(Stage(),"stage")=="dnstesting" || S(Stage(),"stage")=="speedtest");}}
 static string CancelledText(Map st){return Yes(st,"connected")?"Cancelled. Your previous connection was kept.":"Cancelled.";}
 string StageText(){
  if(cancelling)return "Cancelling…";
  var st=Stage();string city=S(st,"city",S(st,"server"));
  if(Yes(st,"back"))return "Going back to your earlier connection";
  long round=Math.Max(1,Num(st,"round")),of=Num(st,"of");
  if(Yes(st,"entry") && S(st,"stage")!="error" && S(st,"stage")!="cancelled")return S(st,"stage").StartsWith("connect")?"Reconnecting to "+city:"Reading the server list";
  switch(S(st,"stage")){
   case "service":return "Starting Obscura's service";
   case "lists":return "Reading the server lists";
   case "ping":return "Checking "+S(st,"count")+" servers, round "+round+" of "+of;
   case "ranked":return "Best match: "+city;
   case "test":return "Testing "+city+", "+((round-1)*of+Num(st,"visit"))+" of "+Num(st,"rounds")*of;
   case "connecting":return "Connecting to "+city;
   case "disconnecting":return "Disconnecting";
   case "connected":return "Connected to "+city;
   case "disconnected":return "Disconnected";
   case "cancelled":case "error":return "";
   case "speedtest":return "Measuring "+S(st,"step");
   case "dnstesting":return "Testing "+S(st,"name")+" DNS, "+S(st,"visit")+" of "+of;
  }
  return foreign?Doing(lastAction,""):"Starting";
 }
 double StageDone(){
  var st=Stage();double of=Math.Max(1,Num(st,"of")),round=Math.Max(1,Num(st,"round"));
  switch(S(st,"stage")){
   case "lists":return .08;
   case "ping":return .1+(testing?.1:.6)*Num(st,"round")/of;
   case "ranked":return testing?.22:.75;
   case "test":return .25+.65*((round-1)*of+Num(st,"visit")-1)/(Math.Max(1,Num(st,"rounds"))*of);
   case "connecting":return .92;
   case "disconnecting":return .5;
   case "connected":case "disconnected":return 1;
   case "speedtest":return S(st,"step")=="latency"?.15:S(st,"step")=="download"?.45:.8;
  }
  return .03;
 }
 static string LastProfile(){var name=Value("LastProfile").Trim('"');return Names().FirstOrDefault(n=>Same(n,name))??Own();}
 static void Remember(string name){Save("LastProfile",name);}
 // "Find a new exit" keeps the rules this connection was made with, unless another profile was chosen since.
 static bool picked;
 string UsedProfile(){return UsedProfile(Parse(Value("ActiveProfile")),S(state,"exit"),picked,LastProfile(),All());}
 static string UsedProfile(Map made,string exit,bool picked,string last,string[] names){
  string name=Called(S(made,"profile"));return !picked && exit!="" && S(made,"exit")==exit && names.Contains(name)?name:last;
 }
 void NewExit(){
  if(S(state,"state")!="connected")throw new Exception("Connect first.");
  Connect(UsedProfile(),false,true);
 }
 static ComboBox ProfileChoice(Panel p){
  var names=Names();var box=Named(Choice(p,new[]{MineTitle}.Concat(names),Array.IndexOf(names,LastProfile())+1),"Connection profile");
  box.SelectionChanged+=(o,e)=>{if(box.SelectedIndex>=0)picked=true;if(box.SelectedIndex>=0)Remember(box.SelectedIndex==0?Own():box.SelectedItem.ToString());};
  return box;
 }
 // ---- Connect when Hopscura starts: once, as soon as there is a network and Obscura is disconnected or its service has stopped.
 long startUntil;                                               // 0: nothing to do
 // "wait", "connect" or "stop". A linked network or a person who acted first is left in charge.
 static string StartStep(bool ready,bool busy,bool acted,Map now){
  string vpn=S(now,"state");
  if(acted || S(now,"networkProfile")!="" || S(now,"blocked")!="" || S(now,"killSwitch")=="blocking" || vpn=="connected" || vpn=="connecting")return "stop";
  return ready && !busy && (vpn=="disconnected" || ServiceOff(now)) && S(now,"network")!=""?"connect":"wait";
 }
 void ConnectOnStart(){
  if(startUntil==0)return;
  string next=Now>startUntil || page==WelcomePage?"stop":StartStep(ready,busy || installing,requested>0,state);
  if(next=="wait")return;
  startUntil=0;
  if(next=="connect")Connect(LastProfile(),false,false,false,"start");
 }
 void Connect(string profile,bool compare,bool fresh,bool speed=false,string why="",bool city=false){
  // A change to My settings made a moment ago counts. The first one also makes them the choice.
  if((profile=="" || IsMine(profile)) && SaveNow() && profile=="" && !city)profile=LastProfile();
  var req=new Map{{"action","connect"},{"where","International"},{"privacyMode",true}};
  if(profile!="")req["profile"]=profile;
  if(compare)req["method"]="compare";
  if(speed)req["speed"]=true;
  if(fresh)req["newExit"]=true;
  if(city)req["sameCity"]=true;
  if(why!="")req["why"]=why;
  Send(req);picked=false;
 }
 // Another server where you already are, keeping the rules this connection was made with.
 void SwitchCity(){
  if(S(state,"state")!="connected")throw new Exception("Connect first.");
  var made=Parse(Value("ActiveProfile"));string name=S(made,"exit")==S(state,"exit")?Called(S(made,"profile")):"";
  Connect(All().Contains(name)?name:"",false,false,false,"",true);
 }
 static List<Map> Favourites(){return Rows(Value("Favourites")).Where(f=>Regex.IsMatch(S(f,"id"),"^[a-z0-9][a-z0-9-]{2,63}$")).ToList();}
 void ConnectExit(Map f){Send(new Map{{"action","connectExit"},{"exit",S(f,"id")}});}
 bool Running(){
  var r=runNow=Read("run.json");if(Now-Num(r,"time")>1200000)return false;
  if(Num(r,"done")>0)return Math.Abs(Now-Num(r,"done"))<1500;
  // Windows can give the id of an ended run to another program.
  try{using(var p=Process.GetProcessById((int)Num(r,"pid"))){return p.ProcessName.Equals("powershell",StringComparison.OrdinalIgnoreCase);}}
  catch(ArgumentException){return false;}catch{return true;}
 }
}
