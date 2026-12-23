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

[assembly:AssemblyVersion("1.3.0.0")]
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
 static readonly string[] Pages={"Overview","Profiles","Networks","Benchmarks","Route history","Firewall","Settings","DNS","Automation","Checks","Timeline","Welcome"};
 // The sidebar's places. One with several pages shows them as tabs.
 static readonly string[] PlaceNames={"Overview","Profiles","Protection","Activity","Settings"},PlaceHints={null,"Profiles, networks and automation","DNS, firewall and checks","Route history, timeline and benchmarks",null};
 static readonly int[][] Groups={new[]{0},new[]{1,2,AutoPage},new[]{DnsPage,5,CheckPage},new[]{4,ActivityPage,3},new[]{6}};
 static readonly int[] NavOrder=Groups.SelectMany(g=>g).ToArray();
 static int GroupOf(int page){return Array.FindIndex(Groups,g=>g.Contains(page));}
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
 string F(string name){return Path.Combine(dir,name);}
 static long Now {get{return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();}}
 static object Val(Map m,string k){object v; return m!=null && m.TryGetValue(k,out v)?v:null;}
 static string S(Map m,string k,string fallback=""){var v=Val(m,k);return v==null?fallback:v.ToString();}
 static bool Yes(Map m,string k){return Equals(Val(m,k),true);}
 static long Num(Map m,string k){long n;return long.TryParse(S(m,k),out n)?n:0;}
 static Map Parse(string raw){try{return Json.Deserialize<Map>(raw)??new Map();}catch{return new Map();}}
 // Shared, so reading never gets in the way of the helper's next write. A file caught half written keeps its last content.
 readonly Map lastRead=new Map();
 Map Read(string file){
  try{
   using(var s=new FileStream(F(file),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))using(var r=new StreamReader(s)){
    var m=Parse(r.ReadToEnd());if(m.Count>0){lastRead[file]=m;return m;}
   }
  }catch(FileNotFoundException){lastRead.Remove(file);}catch(DirectoryNotFoundException){lastRead.Remove(file);}catch(IOException){}catch(UnauthorizedAccessException){}
  return Val(lastRead,file) as Map??new Map();
 }
#if PREVIEW
 static readonly Map Samples=new Map{
  {"AppProfiles","[{\"app\":\"game.exe\",\"profile\":\"Gaming\",\"auto\":true},{\"app\":\"browser.exe\",\"profile\":\"Travel\"}]"},
  {"Schedules","[{\"id\":\"a1\",\"time\":\"08:30\",\"days\":\"1111100\",\"kind\":\"connect\",\"profile\":\"Work\"},{\"id\":\"a2\",\"time\":\"21:00\",\"days\":\"1111111\",\"kind\":\"dns\",\"provider\":\"controld-family\",\"on\":false}]"},
  {"Hotkeys","{\"connect\":\"Ctrl+Alt+H\",\"fresh\":\"Ctrl+Alt+N\"}"},{"EntryTimings","[{\"id\":\"PAR-002\",\"ms\":14,\"t\":1}]"},{"TrustedNetworks","[\"Home\"]"},{"NetworkGuard","1"},
  {"Days",Json.Serialize(Enumerable.Range(0,6).Select(i=>new Map{{"d",DateTime.Today.AddDays(-i).ToString("yyyy-MM-dd")},{"up",20000+i*3500},{"off",i==3?9000:i*300},{"drops",i==2?1:0},{"ms",31.5*900},{"n",900},{"fail",i*2},{"exits",new Map{{"nl-ams-wg-006",15000+i*2000},{"be-bru-wg-101",5000}}}}).ToList())},
  {"ExitHours",Json.Serialize(new[]{"nl-ams-wg-006","be-bru-wg-101"}.SelectMany((x,j)=>Enumerable.Range(j*2,6-j*2).Select(b=>new Map{{"x",x},{"b",b},{"n",60},{"ms",30+j*6+(b==5 && j==0?41.4:b)},{"f",0},{"t","2026-12-20"}})).ToList())}};
 const string SampleCities="{\"locations\":{\"gb-lon\":{\"country\":\"UK\",\"city\":\"London\",\"latitude\":51.514125,\"longitude\":-0.093689},\"gb-mnc\":{\"country\":\"UK\",\"city\":\"Manchester\",\"latitude\":53.5,\"longitude\":-2.216667},\"be-bru\":{\"country\":\"Belgium\",\"city\":\"Brussels\",\"latitude\":50.833333,\"longitude\":4.333333},\"nl-ams\":{\"country\":\"Netherlands\",\"city\":\"Amsterdam\",\"latitude\":52.35,\"longitude\":4.916667},\"us-lax\":{\"country\":\"USA\",\"city\":\"Los Angeles, CA\",\"latitude\":34.05,\"longitude\":-118.24},\"jp-tyo\":{\"country\":\"Japan\",\"city\":\"Tokyo\",\"latitude\":35.68,\"longitude\":139.69}}}";
 static string Value(string name){return Samples.ContainsKey(name)?(string)Samples[name]:name!="Favourites"?"":"[{\"id\":\"mullvad-nl-ams-wg-006\",\"server\":\"nl-ams-wg-006\",\"city\":\"Amsterdam\",\"country\":\"NL\"},{\"id\":\"mullvad-ie-dub-wg-101\",\"server\":\"ie-dub-wg-101\",\"city\":\"Dublin\",\"country\":\"IE\"}]";}
#else
 static string Value(string name){return (string)Registry.GetValue(@"HKEY_CURRENT_USER\"+HK,name,"")??"";}
#endif
 static void Save(string name,object value){Registry.SetValue(@"HKEY_CURRENT_USER\"+HK,name,Json.Serialize(value));}
 // Earlier builds kept settings under the old name. Values already saved under the new one win.
 static void CopyKey(RegistryKey from,RegistryKey to){
  var have=to.GetValueNames();
  foreach(var n in from.GetValueNames())if(!have.Contains(n,StringComparer.OrdinalIgnoreCase))to.SetValue(n,from.GetValue(n,null,RegistryValueOptions.DoNotExpandEnvironmentNames),from.GetValueKind(n));
  foreach(var n in from.GetSubKeyNames())using(var a=from.OpenSubKey(n))using(var b=to.CreateSubKey(n))CopyKey(a,b);
 }
 void MoveOldData(){
  try{
   using(var old=Registry.CurrentUser.OpenSubKey(OldHK)){
    if(old!=null){using(var key=Registry.CurrentUser.CreateSubKey(HK))CopyKey(old,key);Registry.CurrentUser.DeleteSubKeyTree(OldHK,false);}
   }
  }catch(Exception e){MessageBox.Show("Your saved profiles could not be moved: "+e.Message,"Hopscura");}
  var folder=Path.Combine(Path.GetDirectoryName(dir),"ObscuraStreamDeck");
  if(Directory.Exists(dir) || !Directory.Exists(folder))return;
  try{Directory.Move(folder,dir);}
  catch(IOException){Directory.CreateDirectory(dir);try{File.Copy(Path.Combine(folder,"sessions.json"),F("sessions.json"));}catch(IOException){}}
 }
 static List<Map> Rows(string raw){try{return Json.Deserialize<List<Map>>(raw)??new List<Map>();}catch{return new List<Map>();}}
#if PREVIEW
 static string[] Names(){return new[]{"Gaming","Travel","Work"};}
#else
 static string[] Names(){using(var key=Registry.CurrentUser.OpenSubKey(Profiles)){return key==null?new string[0]:key.GetValueNames().Where(n=>Regex.IsMatch(n,@"^[a-zA-Z0-9_-]{1,32}$") && !IsMine(n)).OrderBy(n=>n).ToArray();}}
#endif
#if PREVIEW
 static Map Profile(string n){return Parse("{\"where\":\"Abroad\",\"exclude\":\"FR,US\",\"privacy\":true}");}
#else
 static Map Profile(string n){return Parse((string)Registry.GetValue(@"HKEY_CURRENT_USER\"+Profiles,n,""));}
#endif
 // Resources for controls made by the static helpers.
 static Window shared;
 static string Stamp(Map m,string k){var d=DateTimeOffset.FromUnixTimeMilliseconds(Num(m,k)).LocalDateTime;return d.ToString(d.Year==DateTime.Now.Year?"d MMM, HH:mm":"d MMM yyyy, HH:mm");}
 T Find<T>(string n) where T:class{return (T)window.FindName(n);}
 static T Add<T>(Panel p,T t) where T:UIElement{p.Children.Add(t);return t;}
 // Windows 11 has a cut of its font for large text, a smaller one for codes and server names, and rounder icons. Earlier versions use the second name.
 static readonly FontFamily Large=new FontFamily("Segoe UI Variable Display, Segoe UI"),Code=new FontFamily("Segoe UI Variable Small, Segoe UI"),Glyphs=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
 static TextBlock Text(Panel p,string s,double sz=14,string color=White,bool bold=false){
  var t=Add(p,new TextBlock{Text=s,FontSize=sz,Foreground=B(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center});
  if(sz>=20)t.FontFamily=Large;return t;
 }
 static StackPanel Box(Panel p,string color="#202022"){
  var inner=new StackPanel();
  Add(p,new Border{Background=B(color),CornerRadius=new CornerRadius(12),BorderBrush=B("#333335"),BorderThickness=new Thickness(1),Padding=new Thickness(23,18,23,19),Margin=new Thickness(0,0,0,14),Child=inner});
  return inner;
 }
 static StackPanel Line(Panel p){return Add(p,new StackPanel{Orientation=Orientation.Horizontal});}
 static Cells Columns(Panel p,int n){return Add(p,new Cells{Across=n});}
 // Space for a button docked beside the field.
 static Thickness Beside(Panel p){return new Thickness(0,0,p is DockPanel?12:0,0);}
 // One saved entry in a list inside a card.
 static DockPanel Item(Panel p){
  var line=new DockPanel();
  Add(p,new Border{Background=B("#19191B"),CornerRadius=new CornerRadius(8),Padding=new Thickness(14,9,9,9),Margin=new Thickness(0,8,0,0),MinHeight=58,Child=line});return line;
 }
 static void Gap(Panel p,int h=12){Add(p,new Border{Height=h});}
 static void Hint(Panel p,string message){Text(p,message,13,Muted).Margin=new Thickness(0,6,0,4);}
 static void Label(Panel p,string s){Text(p,s,12,Muted,true).Margin=new Thickness(0,9,0,6);}
 static ComboBox Choice(Panel p,IEnumerable<string> options,int i=0){
  var c=Add(p,new ComboBox{Margin=Beside(p)});
  foreach(var o in options)c.Items.Add(o); if(i>=0 && i<c.Items.Count)c.SelectedIndex=i;return c;
 }
 static TextBox Input(Panel p,string label,string value=""){Label(p,label);return Named(Add(p,new TextBox{Text=value,Margin=Beside(p),MaxLength=180}),label);}
 // What a screen reader calls a control that has no text of its own.
 static T Named<T>(T c,string name) where T:DependencyObject{System.Windows.Automation.AutomationProperties.SetName(c,name);return c;}
 static CheckBox Check(Panel p,string caption,bool value){return Add(p,new CheckBox{Content=caption,IsChecked=value});}
 Button Btn(Panel p,string title,Action a,bool primary=false){
  var b=Add(p,new Button{Content=title,Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center});
  if(primary){b.Background=B("#FF6025");b.Foreground=B("#180E0B");}
  b.Click+=(o,e)=>Safe(a);return b;
 }
 void Safe(Action a){try{a();}catch(Exception e){Note(e.Message,true);}}
 void Note(string message,bool error=false){notice.Text=message;notice.Foreground=B(error?Amber:Peach);feedbackUntil=Now+7000;}
 bool Ask(string message,string action,bool danger=false){return Choose(message,danger,action)==0;}
 bool Current(){
  try{
   // The app and the plugin share the helper. Keep one installed by a newer version of either.
   var mine=HelperVersion(bundle);var theirs=HelperVersion(installed);
   if(mine!=null && theirs!=null && theirs>mine)return true;
   return new[]{"run.ps1","Hopscura.cmd","DnsRelay.cs"}.All(n=>File.ReadAllBytes(Path.Combine(bundle,n)).SequenceEqual(File.ReadAllBytes(Path.Combine(installed,n))));}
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
 void Send(Map req){
  if(preview)return;
  if(!ready){Note("Set up the background helper first.",true);return;}
  if(busy || installing || Running() || Now-requested<2000)throw new Exception("A VPN task is already running.");
  req["origin"]="desktop";
  var path=F("request.json");
  // A request nobody picked up would block every later one.
  if(File.Exists(path) && Math.Abs((DateTime.UtcNow-File.GetLastWriteTimeUtc(path)).TotalSeconds)>20)File.Delete(path);
  File.Delete(F("cancel"));
  if(File.Exists(path))throw new Exception("Another VPN task is starting. Try again in a moment.");
  using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  using(var writer=new StreamWriter(stream)){writer.Write(Json.Serialize(req));}
  requested=Now;busy=true;waiting=true;cancelling=false;Forget();
  lastAction=S(req,"action");
  testing=S(req,"method")=="compare" || S(req,"method")=="test" || Yes(Profile(S(req,"profile")),"test");
  try{
   using(var task=Hidden("schtasks.exe","/Run /TN \""+Job+"\"")){
    if(task.WaitForExit(1500) && task.ExitCode!=0)throw new Exception("Unable to start the VPN task. Run setup again.");
   }
  }catch{busy=false;ready=false;waiting=false;File.Delete(path);throw;}
  Note(lastAction=="disconnect"?"Disconnecting…":lastAction=="privacy"?"Checking your privacy…":lastAction=="speed"?"Testing the speed of this exit…":lastAction=="entry"?"Finding a new entry server…":lastAction=="firewall"?"Checking the firewall…":lastAction=="killswitch"?"Changing the kill switch…":lastAction=="obscura"?"Changing Obscura…":lastAction=="dns"?(S(req,"mode")=="speed"?"Testing DNS providers…":"Changing DNS…"):"Connecting…");
 }
 void CancelJob(){File.WriteAllText(F("cancel"),"");cancelling=true;Note("Cancelling. This waits for the current step.");}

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
 bool Quiet {get{return requested>0 && Num(RunInfo(),"time")<requested+60000 && (lastAction=="privacy" || lastAction=="firewall" || lastAction=="dns" || lastAction=="killswitch" || lastAction=="obscura" || lastAction=="speed") && (Stage().Count<3 || S(Stage(),"stage")=="dnstesting" || S(Stage(),"stage")=="speedtest");}}
 string StageText(){
  if(cancelling)return "Cancelling…";
  var st=Stage();string city=S(st,"city",S(st,"server"));
  long round=Math.Max(1,Num(st,"round")),of=Num(st,"of");
  if(Yes(st,"entry"))return S(st,"stage")=="connecting"?"Reconnecting to "+city:"Reading the server list";
  switch(S(st,"stage")){
   case "lists":return "Reading the server lists";
   case "ping":return "Checking "+S(st,"count")+" servers, round "+round+" of "+of;
   case "ranked":return "Best match: "+city;
   case "test":return "Testing "+city+", "+((round-1)*of+Num(st,"visit"))+" of "+Num(st,"rounds")*of;
   case "connecting":return "Connecting to "+city;
   case "disconnecting":return "Disconnecting";
   case "speedtest":return "Measuring "+S(st,"step");
   case "dnstesting":return "Testing "+S(st,"name")+" DNS, "+S(st,"visit")+" of "+of;
  }
  return "Starting";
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
   case "speedtest":return S(st,"step")=="latency"?.15:S(st,"step")=="download"?.45:.8;
  }
  return .03;
 }
 // Two borders: the default progress bar cannot be drawn in the app's colours without a template.
 static Border Bar(Panel p,double width,out Border fill){
  fill=new Border{Background=B(Accent),CornerRadius=new CornerRadius(2),HorizontalAlignment=HorizontalAlignment.Left,Width=0};
  return Add(p,new Border{Background=B("#4A3A35"),CornerRadius=new CornerRadius(2),Height=4,Width=width,HorizontalAlignment=HorizontalAlignment.Left,Child=fill,Visibility=Visibility.Hidden});
 }

 // The profile chosen last, by name. Otherwise My settings, which is "" until something in it is changed.
 static string LastProfile(){var name=Value("LastProfile").Trim('"');return Names().Contains(name)?name:Own();}
 static void Remember(string name){Save("LastProfile",name);}
 // "Find a new exit" keeps the rules this connection was made with, unless another profile was chosen since.
 static bool picked;
 string UsedProfile(){return UsedProfile(Parse(Value("ActiveProfile")),S(state,"exit"),picked,LastProfile(),All());}
 static string UsedProfile(Map made,string exit,bool picked,string last,string[] names){
  string name=S(made,"profile");return !picked && exit!="" && S(made,"exit")==exit && names.Contains(name)?name:last;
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
 // ---- Connect when Hopscura starts: once, as soon as there is a network and Obscura says it is disconnected.
 long startUntil;                                               // 0: nothing to do
 // "wait", "connect" or "stop". A linked network or a person who acted first is left in charge.
 static string StartStep(bool ready,bool busy,bool acted,Map now){
  string vpn=S(now,"state");
  if(acted || S(now,"networkProfile")!="" || S(now,"blocked")!="" || S(now,"killSwitch")=="blocking" || vpn=="connected" || vpn=="connecting")return "stop";
  return ready && !busy && vpn=="disconnected" && S(now,"network")!=""?"connect":"wait";
 }
 void ConnectOnStart(){
  if(startUntil==0)return;
  string next=Now>startUntil || page==WelcomePage?"stop":StartStep(ready,busy || installing,requested>0,state);
  if(next=="wait")return;
  startUntil=0;
  if(next=="connect")Connect(LastProfile(),false,false,false,"start");
 }
 void Connect(string profile,bool compare,bool fresh,bool speed=false,string why="",bool city=false){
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
  var made=Parse(Value("ActiveProfile"));string name=S(made,"exit")==S(state,"exit")?S(made,"profile"):"";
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
 void Tick(){
  if(preview)return;
  Forget();
  CheckForUpdate();
  setup.Visibility=ready || page==0?Visibility.Collapsed:Visibility.Visible;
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
  if(waiting && !File.Exists(F("request.json")))waiting=false;
  if(waiting && Now-requested>15000){waiting=false;File.Delete(F("request.json"));Note("Windows did not start the VPN task. Try again, or restart the PC if it keeps happening.",true);}
  if(!busy)cancelling=false;
  disconnecting=busy && (S(Stage(),"stage")=="disconnecting" || (Stage().Count==0 && lastAction=="disconnect" && Now-requested<20000));
  cancel.Visibility=busy && !disconnecting && page!=0?Visibility.Visible:Visibility.Collapsed;
  var st=Read("status.json");
  if(Num(st,"time")>lastStatus && Num(st,"time")>=requested && Now-Num(st,"time")<30000){
   status=st;lastStatus=Num(st,"time");
   string stage=S(st,"stage");
   string msg=S(st,"text",stage=="connected"?(Yes(st,"entry")?"Now entering through "+S(st,"relayCity",S(st,"relay"))+". Your exit is the same":"Connected to "+S(st,"city")):stage=="disconnected"?"Disconnected":stage=="cancelled"?"Cancelled. Your previous connection was kept.":StageText());
   if(stage=="leak"){KeepPrivacy(st);msg=Verdict(Privacy(st))+".";}
   if(stage=="killswitch" && page==0)UpdateOverview();
   bool killFailed=stage=="connected" && S(st,"killError")!="";
   if(killFailed)msg+=", but the kill switch did not start. "+S(st,"killError");
   bool dnsFailed=S(st,"dnsError")!="";
   if(dnsFailed)msg+=", but its DNS was not applied. "+S(st,"dnsError");
   Note(msg,stage=="error" || dnsFailed || killFailed || (stage=="dns" && !Yes(st,"ok")));
   ObscuraDone(st);
   if(stage=="dns" && page==DnsPage && S(st,"mode")=="speed")FillSpeed();
   if((stage=="firewall" || stage=="killswitch") && page==5)Open(5);
   if((stage=="connected" || stage=="speed") && page==3)Open(3);
   if((stage=="leak" || lastAction=="privacy") && page==CheckPage)FillPrivacy();
  }
  if(Now>feedbackUntil){
   notice.Foreground=B(Muted);
   notice.Text=!ready?"Setup pending   ·   You can create profiles now.":busy?StageText():
    Held?"The kill switch is blocking the internet until the VPN is back.":
    S(state,"blocked")!=""?"Disconnected because a hop was in the wrong country. "+S(state,"blocked"):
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
 // Nobody is looking while the window is in the tray or minimised. It is brought up to date as it returns.
 bool Seen {get{return window.IsVisible && window.WindowState!=WindowState.Minimized;}}
 void UpdatePage(){
  if(page==0)UpdateOverview();
  if(page==1)AutoSave();
  if(page==3 && benchmarkStep!=null){
   bool running=busy && (!Quiet || lastAction=="speed") && !disconnecting;
   benchmarkStep.Text=running?StageText():"";benchmarkBar.Visibility=benchmarkStep.Visibility=running?Visibility.Visible:Visibility.Collapsed;
   if(running)Glide(benchmarkFill,benchmarkBar.Width*StageDone(),S(Stage(),"stage")=="connecting");else ResetBar(benchmarkFill);runBenchmark.IsEnabled=!busy;runSpeed.IsEnabled=!busy && ready && S(state,"state")=="connected";
   if(mineServer!=S(state,"server"))ShowSpeed();
  }
  if(page==6){ShowLimit();UpdateObscura();}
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
  string phase=S(state,"state"),network=S(state,"network");
  return (phase==""?"Monitor active":char.ToUpperInvariant(phase[0])+phase.Substring(1))+"   ·   "+(network==""?"No network":"Network: "+network);
 }
 void Open(int index){
  if(!MayLeave())return;
  editor=null;benchmarkStep=null;latencyBars=null;killName=null;trust=null;map=null;hareRun=null;privacyRows=null;privacyRun=siteRun=null;rotateNext=null;
  Find<StackPanel>("PageActions").Children.Clear();
  currentHero=null;
  page=index;setup.Visibility=ready || preview || index==0?Visibility.Collapsed:Visibility.Visible;content.Children.Clear();Find<ScrollViewer>("Scroll").ScrollToTop();
  int group=GroupOf(index);Find<TextBlock>("TitleText").Text=group<0?Pages[index]:PlaceNames[group];
  for(int i=0;i<places.Length;i++){places[i].Tag=i==group?"on":null;places[i].Foreground=B(i==group?Accent:Muted);}
  ShowTabs(group,index);
  switch(index){case 0:Overview();break;case 1:EditProfile("");break;case 2:Networks();break;case 3:Benchmarks();break;case 4:History();break;case 5:Firewall();break;case 6:Settings();break;case DnsPage:DnsView();break;case AutoPage:AutomationView();break;case CheckPage:ChecksView();break;case ActivityPage:ActivityView();break;case WelcomePage:WelcomeView();break;}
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
 TextBlock link,relay,exit,relayId,exitId,transport,latency,verdict,networkLabel,connectionDetail,relayCode,exitCode;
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
 static TextBlock Mono(Panel p,string name,string color=Muted,double size=13){
  var line=Text(p,name,size,color);line.FontFamily=Code;return line;
 }
 static TextBlock Icon(Panel p,string glyph,string color=Accent,double size=16){
  var t=Text(p,glyph,size,color);t.FontFamily=Glyphs;return t;
 }
 static TextBlock Metric(Panel p,string glyph,string name){
  var col=Add(p,new StackPanel());
  var line=Line(col);Icon(line,glyph,Peach,14).Margin=new Thickness(0,0,8,0);
  Text(line,name,13,Muted);Gap(col,6);return Text(col,"—",18,White,true);
 }
 static TextBlock Endpoint(Panel p,string title,out TextBlock code,out TextBlock id){
  Text(p,title,13,Muted,true);
  Gap(p,6);
  var place=Add(p,new DockPanel{LastChildFill=false});
  var badge=Add(place,new Border{CornerRadius=new CornerRadius(5),Padding=new Thickness(7,3,7,3),Background=B("#373031"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)});
  var panel=new StackPanel();badge.Child=panel;
  code=Mono(panel,"—",Peach,14);
  var name=Text(place,"",23,White,true);name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
  Gap(p,5);id=Mono(p,"");return name;
 }
 static TextBlock Flag(Panel p,string glyph,string title){
  var line=Line(p);Icon(line,glyph,Muted,15).Margin=new Thickness(0,0,8,0);
  Text(line,title,13,Muted);var t=Text(line,"",13,White,true);t.Margin=new Thickness(7,0,0,0);return t;
 }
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
 static void OnBanner(Button b,bool primary){b.Background=B(primary?"#FF6025":"#3A3638");b.Foreground=B(primary?"#180E0B":White);}
 TextBlock Chip(Panel p,string glyph,string name,int target,out Button chip){
  var line=new StackPanel{Orientation=Orientation.Horizontal};
  Icon(line,glyph,"#D6CDCA",13).Margin=new Thickness(0,1,7,0);
  if(name!="")Text(line,name,13,"#D6CDCA").Margin=new Thickness(0,0,5,0);
  var value=Text(line,"",13,White,true);value.TextWrapping=TextWrapping.NoWrap;value.TextTrimming=TextTrimming.CharacterEllipsis;value.MaxWidth=150;
  chip=Btn(p,"",()=>Open(target));chip.Content=line;chip.Background=B("#CC191719");chip.MinHeight=28;chip.Padding=new Thickness(10,4,11,5);chip.Margin=new Thickness(0,0,8,0);
  return value;
 }
 void Overview(){
  var hero=Add(content,new Grid{Height=186,Background=B("#201F21"),Margin=new Thickness(0,0,0,16)});
  hero.SizeChanged+=(o,e)=>{hero.Clip=new RectangleGeometry(new Rect(0,0,hero.ActualWidth,hero.ActualHeight),14,14);};
  hero.Loaded+=(o,e)=>hero.Height=HeroHeight(window.ActualHeight);
  currentHero=hero;
  var skyline=Add(hero,new Skyline{IsHitTestVisible=false});
  RenderOptions.SetEdgeMode(skyline,EdgeMode.Aliased);
  hareRun=Add(hero,new HareRun{IsHitTestVisible=false,Margin=new Thickness(350,0,0,0)});
  RenderOptions.SetEdgeMode(hareRun,EdgeMode.Aliased);
  var summary=Add(hero,new StackPanel{Margin=new Thickness(24,0,0,0),VerticalAlignment=VerticalAlignment.Center,Width=400,HorizontalAlignment=HorizontalAlignment.Left});
  link=Text(summary,"",29,White,true);
  connectionDetail=Text(summary,"",14,"#D6CDCA");connectionDetail.Margin=new Thickness(0,2,0,0);
  connectionDetail.TextWrapping=TextWrapping.NoWrap;connectionDetail.TextTrimming=TextTrimming.CharacterEllipsis;
  progress=Bar(summary,285,out progressFill);progress.HorizontalAlignment=HorizontalAlignment.Left;progress.Margin=new Thickness(0,12,0,9);
  stepLine=Line(summary);stepLine.Margin=new Thickness(0,0,0,12);stepLook=null;
  chips=Line(summary);chips.Margin=new Thickness(0,9,0,11);Button killChip;
  dnsStatus=Chip(chips,"\uE774","",DnsPage,out dnsChip);
  killStatus=Chip(chips,"\uE72E","Kill switch",5,out killChip);
  Named(dnsChip,"DNS settings");Named(killChip,"Kill switch settings");
  var press=Line(summary);
  toggle=Btn(press,"Connect",ToggleVpn,true);toggle.MinWidth=132;
  toggle.Margin=new Thickness(0);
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
  killTip.Padding=new Thickness(24,7,12,8);
  Soft(Btn(tipButtons,"Turn on",()=>KillOn(true)),"Turn on the kill switch").ToolTip="Blocks the internet until the VPN is back. It also stops connections Hopscura cannot move into the VPN, such as a call that was already open.";
  var hide=Soft(Btn(tipButtons,"",()=>{Save("KillTip","0");UpdateOverview();}),"Hide the kill switch tip");hide.Content=Glyph("\uE711");hide.ToolTip="Hide";hide.Margin=new Thickness(0);
  Text(tipRow,"The kill switch is off, so programs use your normal connection if the VPN drops.",13,Muted).VerticalAlignment=VerticalAlignment.Center;
  var first=Box(content);
  setupCard=(Border)first.Parent;
  SetupStep(first,"01","Prepare your profiles","You can create and edit them before setting up the helper.");
  SetupStep(first,"02","Approve the helper when you’re ready","Windows will ask for administrator approval to install the background tasks.");
  SetupStep(first,"03","Connect from the app or Stream Deck","The keys keep working when you close this window.");
  var top=Box(content);
  routeCard=(Border)top.Parent;
  var path=Add(top,new Grid());
  path.ColumnDefinitions.Add(new ColumnDefinition());path.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(104)});path.ColumnDefinitions.Add(new ColumnDefinition());
  var a=Add(path,new StackPanel());var b=Add(path,new StackPanel());Grid.SetColumn(b,2);
  var arrow=Add(path,new Grid{Margin=new Thickness(0,0,28,0),VerticalAlignment=VerticalAlignment.Center});Grid.SetColumn(arrow,1);
  Add(arrow,new System.Windows.Shapes.Line{X1=0,X2=72,Y1=0,Y2=0,Stroke=B("#A45B40"),StrokeThickness=2,StrokeDashArray=new DoubleCollection{2,3},VerticalAlignment=VerticalAlignment.Center});
  var point=Add(arrow,new Border{Background=B("#3F2B24"),Width=32,Height=32,CornerRadius=new CornerRadius(16),HorizontalAlignment=HorizontalAlignment.Center});
  var icon=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};point.Child=icon;Icon(icon,"\uE72A");
  relay=Endpoint(a,"Obscura relay",out relayCode,out relayId);
  exit=Endpoint(b,"Mullvad exit",out exitCode,out exitId);
  // Each hop's buttons sit under it.
  var forEntry=Line(a);var forExit=Line(b);forEntry.Margin=forExit.Margin=new Thickness(-9,5,0,0);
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
  latencyColumn=fact("\uE9D9","Latency");latency=Text(latencyColumn,"—",15,White,true);latencyNote=Text(latencyColumn,"",13,Muted);latencyNote.Margin=new Thickness(9,1,0,0);
  var carrier=fact("\uE72E","Transport");transport=Text(carrier,"—",13,Muted,true);portNote=Text(carrier,"",13,Muted,true);portNote.Margin=new Thickness(9,0,0,0);
  verdict=Text(fact("\uE7BA","Route check"),"—",13,Muted,true);
  advice=Add(routeStats,new DockPanel{Margin=new Thickness(0,12,0,0)});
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
   Save("Favourites",rows);UpdateFavourites();
  });
  Soft(addFavourite,"Add this exit to favourites").Margin=new Thickness(0,0,-9,0);DockPanel.SetDock((UIElement)addFavourite.Parent,Dock.Right);
  Text(heading,"Favourites",17,White,true).VerticalAlignment=VerticalAlignment.Center;
  favouriteList=Add(saved,new StackPanel{Margin=new Thickness(0,2,0,0)});favouriteLook=null;
  if(Value("RouteMap")!="0"){
   mapCard=Add(content,new Border{Background=B("#202022"),CornerRadius=new CornerRadius(12),BorderBrush=B("#333335"),BorderThickness=new Thickness(1),Padding=new Thickness(1),Margin=new Thickness(0,0,0,14)});
   map=new RouteMap{Height=172,IsHitTestVisible=false};mapCard.Child=map;RenderOptions.SetEdgeMode(map,EdgeMode.Unspecified);Named(map,"Map of your route");
  }
  var actions=Find<StackPanel>("PageActions");
  dns=Btn(actions,"Check privacy",RunPrivacy);dns.Margin=new Thickness(0);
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
   var go=Btn(right,here?"In use":"Connect",()=>ConnectExit(f));go.IsEnabled=!here && !busy && (ready || preview);HopButton(go,"").MinWidth=82;go.Margin=new Thickness(0,0,2,0);
   Named(go,"Connect to "+S(f,"server"));
   var remove=Btn(right,"",()=>{var left=Favourites();left.RemoveAll(x=>S(x,"id")==S(f,"id"));Save("Favourites",left);UpdateFavourites();});remove.Content=Glyph("\uE711");remove.Background=Brushes.Transparent;remove.Padding=new Thickness(9,6,9,7);remove.MinHeight=34;remove.Margin=new Thickness(0);
   Named(remove,"Remove "+S(f,"server"));remove.ToolTip="Remove from favourites";
   var words=Add(line,new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)});
   var place=Text(words,S(f,"city")+", "+CountryName(S(f,"country")),14,White,true);place.ToolTip=place.Text;
   foreach(var t in new[]{place,Mono(words,S(f,"server"),Muted,12)}){t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;}
  }
 }
 void Settings(){
  LookCard();
  var app=Box(content);
  Text(app,"App",17,White,true);Gap(app,5);
  Setting(app,"Start with Windows","Opens in the tray when you sign in.",!preview && StartsWithWindows(),StartWithWindows);
  Setting(app,"Connect when Hopscura starts","Uses the profile you last connected with. Does nothing if the VPN is already on or a rule is in charge.",Value("ConnectOnStart")=="1",on=>Save("ConnectOnStart",on?1:0));
  Setting(app,"Close to tray","Closing the window keeps Hopscura running next to the clock. Choose Exit in the tray menu to quit.",Value("CloseToTray")=="1",on=>Save("CloseToTray",on?1:0));
  Setting(app,"Show the route map","Your country, the relay and the exit on the Overview page. Drawn on this PC. Nothing is looked up.",Value("RouteMap")!="0",on=>Save("RouteMap",on?1:0));
  Setting(app,"Bunny runs while connecting","In the banner and on the route map. Stays still if animation is turned off in Windows. Stream Deck has its own setting.",Value("Bunny")!="0",on=>{Save("Bunny",on?1:0);ReadBunny();});
  Setting(app,"Ask before a new entry server","Finding one disconnects you for a few seconds. Only asks while the kill switch is off.",Value("EntryWarning")!="0",on=>Save("EntryWarning",on?1:0));
  Setting(app,"Check for updates","Asks GitHub once a day and tells you if there is a newer version. Also applies to the Stream Deck plugin.",Value("CheckUpdates")!="0",on=>{
   Save("CheckUpdates",on?1:0);nextUpdateCheck=0;if(!on)Find<Button>("Update").Visibility=Visibility.Collapsed;});
  Setting(app,"Show notifications","Tells you when checks start failing, strict mode disconnects you or your DNS provider stops answering.",Value("Notifications")=="1",on=>Save("Notifications",on?1:0));
  Btn(Line(app),"Open the welcome guide",()=>{step=0;tasks=null;Open(WelcomePage);}).Margin=new Thickness(0,12,0,0);
  ObscuraCard();
  WarningCard();
  ToolCards();
 }
 void Setting(Panel p,string name,string about,bool value,Action<bool> save){
  var box=Check(p,name,value);
  box.Margin=new Thickness(0,9,0,0);
  Text(p,about,13,Muted).Margin=new Thickness(0,2,60,4);
  bool reverting=false;
  // Not Click: assistive tools flip the switch without one.
  RoutedEventHandler changed=(o,e)=>{if(!reverting)Safe(()=>{
   bool on=box.IsChecked==true;
   try{save(on);}catch{reverting=true;box.IsChecked=!on;reverting=false;throw;}
   Note(name+(on?" is on.":" is off."));
  });};
  box.Checked+=changed;box.Unchecked+=changed;
 }
 // One limit for the app and every key: baseline + percent + extra ms. The monitor reads it on its next pass.
 static int Limit(string name,int low,int high,int fallback){int n;return int.TryParse(Value(name),out n) && n>=low && n<=high?n:fallback;}
 void WarningCard(){
  var box=Box(content);
  Text(box,"Slow connection warning",17,White,true);
  Hint(box,"Hopscura checks your connection every 20 seconds. SLOW appears when the last five checks are typically above this limit. LOSS appears when three of the last five fail. Stream Deck keys use the same limit.");
  var row=Add(box,new DockPanel());
  var save=Btn(Line(row),"Save limit",SaveLimit);save.VerticalAlignment=VerticalAlignment.Bottom;save.Margin=new Thickness(0);
  DockPanel.SetDock((UIElement)save.Parent,Dock.Right);
  var fields=Columns(row,2);fields.Margin=new Thickness(0,0,12,0);
  slowPercent=Input(Add(fields,new StackPanel()),"Above your normal latency, %",Limit("SlowPercent",0,300,50).ToString());
  slowExtra=Input(Add(fields,new StackPanel()),"Plus, ms",Limit("SlowExtraMs",5,500,20).ToString());
  slowPercent.MaxLength=slowExtra.MaxLength=3;
  limitExample=Text(box,"",13,Muted);limitExample.Margin=new Thickness(0,10,0,0);
  slowPercent.TextChanged+=(o,e)=>ShowLimit();slowExtra.TextChanged+=(o,e)=>ShowLimit();ShowLimit();
 }
 bool ReadLimit(out int percent,out int extra){
  extra=0;
  return int.TryParse(slowPercent.Text.Trim(),out percent) && int.TryParse(slowExtra.Text.Trim(),out extra) && percent>=0 && percent<=300 && extra>=5 && extra<=500;
 }
 void ShowLimit(){
  int percent,extra;
  if(!ReadLimit(out percent,out extra)){limitExample.Text="Use 0 to 300 % and 5 to 500 ms.";limitExample.Foreground=B(Amber);return;}
  bool live=Val(state,"baseline")!=null;long from=live?Num(state,"baseline"):30;
  limitExample.Text=(live?"Your normal latency is ":"For example, if your normal latency is ")+from+" ms, SLOW appears above "+Math.Round(from*(1+percent/100.0)+extra)+" ms.";
  limitExample.Foreground=B(Muted);
 }
 void SaveLimit(){
  int percent,extra;
  if(!ReadLimit(out percent,out extra))throw new Exception("Use 0 to 300 % and 5 to 500 ms.");
  Save("SlowPercent",percent);Save("SlowExtraMs",extra);Note("Saved the warning limit.");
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
   :Val(state,"baseline")==null?"The first checks failed, so there is no normal latency to compare with. Only LOSS warnings are active."
   :"The last "+last+" checks were typically "+Ms(state,"recent")+". "+(Num(state,"failedProbes")==0?"None":S(state,"failedProbes"))+" failed.";
  healthReason.Foreground=B(warned?Amber:Muted);
  // The figures behind the verdict, for anyone who wants them.
  latencyColumn.ToolTip=!known?null:blind || learning?healthReason.Text:"Normally "+Ms(state,"baseline")+". Warns above "+Ms(state,"limit")+". "+healthReason.Text;
  OnCard(switchRoute,warned);switchRoute.Margin=new Thickness(warned?9:0,0,4,0);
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
  killStatus.Text=KillText();killStatus.Foreground=B(Held || S(state,"killError")!=""?Amber:killStatus.Text=="On"?Good:White);
  link.Text=installingNow?"Set up Hopscura":on?"Connected":state.Count==0?"Checking connection":Yes(state,"missing")?"Obscura not found":phase=="disconnected"?"Disconnected":phase=="disconnecting"?"Disconnecting…":phase=="connecting"?"Connecting…":"Status unavailable";
  // The cities are right below while connected.
  connectionDetail.Text=installingNow?"Enable live status and silent VPN controls.":on?"":phase=="disconnected"?"Ready: "+Shown(LastProfile()):Yes(state,"missing")?"Install Obscura VPN and sign in first.":S(state,"text")!=""?S(state,"text"):"Waiting for the background monitor…";
  bool working=busy && !installingNow && !Quiet;
  if(working){
   link.Text=cancelling?"Cancelling…":disconnecting?"Disconnecting…":Yes(Stage(),"entry") || (lastAction=="entry" && Stage().Count<3)?"Changing entry…":S(Stage(),"stage")=="test"?"Testing exits…":S(Stage(),"stage")=="connecting"?"Connecting…":"Finding an exit…";
   connectionDetail.Text=StageText();
   Glide(progressFill,progress.Width*StageDone(),S(Stage(),"stage")=="connecting");
  }else ResetBar(progressFill);
  connectionDetail.Visibility=connectionDetail.Text==""?Visibility.Collapsed:Visibility.Visible;
  progress.Visibility=working?Visibility.Visible:Visibility.Collapsed;ShowSteps(working);
  ((FrameworkElement)toggle.Parent).Margin=new Thickness(0,installingNow?14:0,0,0);
  chips.Visibility=working || installingNow?Visibility.Collapsed:Visibility.Visible;
  relay.Text=on?S(state,"relayCity",S(state,"relay")):phase=="disconnected"?"No relay":"Unavailable";
  exit.Text=on?S(state,"city"):phase=="disconnected"?"No exit":"Unavailable";
  relay.ToolTip=on?relay.Text+"\n"+S(state,"relay"):null;exit.ToolTip=on?exit.Text+"\n"+S(state,"server"):null;
  relayCode.Text=on?S(state,"relayCountry","—"):"—";exitCode.Text=on?S(state,"country","—"):"—";
  relayId.Text=S(state,"relay","First hop");exitId.Text=S(state,"server","Second hop");
  transport.Text=S(state,"transport","—").ToUpperInvariant();
  // Only a port that may cause trouble is worth a line. Any other shows when pointing at the transport.
  string port=on && Num(state,"port")>0?"Port "+Num(state,"port"):"";portNote.Text=Num(state,"port")==53?port:"";portNote.Foreground=B(Amber);
  portNote.Visibility=portNote.Text==""?Visibility.Collapsed:Visibility.Visible;transport.ToolTip=port==""?null:port;
  latency.Text=Val(state,"ms")==null?"—":S(state,"ms")+" ms";
  verdict.Text=S(state,"route","—");verdict.Foreground=B(Amber);
  // The route is checked all the time, but only a problem needs a place here.
  bool wrong=on && verdict.Text!="Match" && verdict.Text!="—";
  ((FrameworkElement)verdict.Parent).Visibility=wrong?Visibility.Visible:Visibility.Collapsed;
  routeStats.Visibility=on?Visibility.Visible:Visibility.Collapsed;
  UpdateHealth(on);UpdateSpark(on);
  networkStatus.Text=S(state,"networkProfile")==""?"":"This network uses the profile "+S(state,"networkProfile")+".";
  networkStatus.Visibility=networkStatus.Text==""?Visibility.Collapsed:Visibility.Visible;
  applyNow.Visibility=on && picked && !busy && !installingNow?Visibility.Visible:Visibility.Collapsed;
  string dnsLook=S(Dns,"health")=="paused"?"Filter paused":DnsProblem!=""?"Not answering":S(Dns,"name").Split(',')[0];
  dnsStatus.Text=dnsLook;dnsStatus.ToolTip=S(Dns,"name");dnsStatus.Foreground=B(DnsProblem!="" || dnsLook=="Filter paused"?Amber:White);
  dnsChip.Visibility=on && dnsLook!=""?Visibility.Visible:Visibility.Collapsed;
  toggle.Content=installingNow?(installing?"Setting up…":"Set up helper"):working?"Cancel":VpnActive?"Disconnect":"Connect";
  toggle.IsEnabled=working?!cancelling && !disconnecting:!busy && !installing && (installingNow || phase=="disconnected" || VpnActive);
  OnBanner(toggle,toggle.Content as string!="Disconnect" && toggle.Content as string!="Cancel");
  UpdateHops(on,working,installingNow);dns.IsEnabled=on && !busy && !installingNow;
  dns.Visibility=installingNow?Visibility.Collapsed:Visibility.Visible;
  bool filtered=S(policy,"only")!="" || S(policy,"exclude")!="",pinned=S(policy,"relay")!="";
  filterNote.Text=LastProfile()!=""?"":pinned?"Entry server "+S(policy,"relay")+" is still chosen. Restore defaults on the Firewall page to let Obscura pick.":filtered?"Blocked first-hop countries from the Firewall page still apply.":"";
  filterNote.Visibility=filterNote.Text==""?Visibility.Collapsed:Visibility.Visible;
  UpdateFavourites();
  UpdateMap();UpdateHare();
 }
 // The open profile page: whether it differs from what is stored, and how to store it.
 sealed class Editor {public bool Auto,Tried;public string Seen;public Func<string> Look;public string Name;public Func<bool> Changed;public Func<string> Save;}
 bool MayLeave(){
  if(editor==null || !editor.Changed())return true;
  if(editor.Auto){
   string why;try{editor.Save();return true;}catch(Exception e){why=e.Message;}
   return Choose("Leave without saving your last change? "+why,false,"Leave")==0;
  }
  int answer=Choose("Save your changes to "+(editor.Name==""?"the new profile":editor.Name)+"?",false,"Save","Don't save");
  return answer==1 || (answer==0 && editor.Save()!=null);
 }
 // "route" opens it on a route that still needs a country. "seed" fills in a new profile.
 void EditProfile(string name,int route=-1,Map seed=null){
  content.Children.Clear();Find<StackPanel>("PageActions").Children.Clear();
  bool mine=IsMine(name);var p=mine?MineNow():seed??Profile(name);var r=Val(p,"relay") as Map;
  var row=Add(content,new DockPanel());var right=Line(row);DockPanel.SetDock(right,Dock.Right);
  Btn(right,"New profile",()=>{if(MayLeave())EditProfile("");}).Margin=new Thickness(0);
  var names=Named(Choice(row,new[]{"Create a profile",MineTitle}.Concat(Names()),0),"Profile to edit");
  int here=name==""?0:mine?1:names.Items.IndexOf(name);names.SelectedIndex=here;
  bool reverting=false;
  // After the list has closed, so the question is not shown over it.
  names.SelectionChanged+=(o,e)=>{if(!reverting && names.SelectedIndex>=0)window.Dispatcher.BeginInvoke(new Action(()=>{
   string next=names.SelectedIndex==0?"":names.SelectedIndex==1?Mine:names.SelectedItem.ToString();bool leave=false;
   Safe(()=>leave=MayLeave());
   if(leave)EditProfile(next);else{reverting=true;names.SelectedIndex=here;reverting=false;}
  }));};
  Gap(content);var box=Box(content);
  var pair=Columns(box,2);var a=Add(pair,new StackPanel());var b=Add(pair,new StackPanel());
  var title=Input(a,"Profile name",name);
  if(mine){a.Children.Clear();Text(a,MineTitle,17,White,true).Margin=new Thickness(0,9,0,0);Hint(a,"Used when no profile is chosen. Saves as you change it.");}
  else if(seed!=null)title.Loaded+=(o,e)=>title.Focus();
  Label(b,"Route");
  var mode=Choice(b,RouteNames,route>=0?route:Math.Max(0,Array.IndexOf(Modes,S(p,"where"))));Named(mode,"Route");
  var shared=Add(box,new StackPanel());
  var avoid=Countries(shared,"Never use on either hop",S(p,"exclude"),"exits","relays");
  var guidance=Text(shared,"",13,Muted);guidance.Margin=new Thickness(0,6,0,5);
  var individual=Add(box,new StackPanel());
  var countries=Countries(individual,"Exit in one of these countries",S(p,"countries"),"exits");
  var excluded=Countries(individual,"Never exit in",S(p,"exclude"),"exits");
  var cols=Columns(individual,2);
  var only=Countries(Add(cols,new StackPanel()),"First hop only in (optional)",S(r,"only"),"relays");
  var deny=Countries(Add(cols,new StackPanel()),"First hop never in (optional)",S(r,"exclude"),"relays");
  Action adjust=()=>{
   bool both=mode.SelectedIndex<2;
   shared.Visibility=both?Visibility.Visible:Visibility.Collapsed;
   individual.Visibility=both?Visibility.Collapsed:Visibility.Visible;
   countries.Root.Visibility=mode.SelectedIndex==4?Visibility.Visible:Visibility.Collapsed;
   guidance.Text=mode.SelectedIndex==0?"The country set in Windows is avoided automatically. Adding more is optional.":"Choose at least one country to avoid.";
  };
  mode.SelectionChanged+=(o,e)=>adjust();adjust();
  var entry=EntryField(box,S(r,"id"));
  Hint(box,"Connecting with a profile replaces the first-hop rules on the Firewall page.");

  var options=Box(content);
  Text(options,"Route preferences",17,White,true);Gap(options,5);
  var split=Check(options,SplitTitle,Yes(p,"separate"));
  var strict=Check(options,"Disconnect if a hop ends up in the wrong country",Yes(p,"strict"));
  Hint(options,"Works while this app or Stream Deck is running. After disconnecting, your traffic can leave outside the VPN.");
  var privacy=Check(options,"Privacy Mode: choose an exit without pinging servers directly",(name=="" && seed==null) || Yes(p,"privacy"));
  var test=Check(options,"Test the best five exits before connecting (takes a few minutes)",Yes(p,"test"));
  var dnsField=DnsPicker(options,Val(p,"dns") as Map);
  var actions=Find<StackPanel>("PageActions");
  string stored="";Func<string> fields=null;
  Func<string> save=()=>{
   string n=mine?Mine:title.Text.Trim();
   if(!Regex.IsMatch(n,@"^[a-zA-Z0-9_-]{1,32}$"))throw new Exception("Use 1–32 letters, digits, hyphens or underscores for the profile name.");
   if(!mine && IsMine(n))throw new Exception("That name is taken by My settings. Choose another.");
   int i=mode.SelectedIndex;
   var include=i==4?countries.Codes():"";
   var skip=i<2?avoid.Codes():excluded.Codes();
   var allow=i<2?"":only.Codes();
   var block=i<2?skip:deny.Codes();
   if((i==4 && include=="") || (i==1 && skip==""))throw new Exception("Choose at least one country.");
   string first=entry.Id();
   if(first!="" && !EntryAllowed(entry.Country(),allow,block))throw new Exception("Entry server "+first+" is in a country this profile does not allow for the first hop.");
   if(allow.Split(',').Intersect(block.Split(',')).Any(x=>x!=""))throw new Exception("The first hop cannot be both only in and never in the same country.");
   if(!mine && !n.Equals(name,StringComparison.OrdinalIgnoreCase) && Names().Contains(n,StringComparer.OrdinalIgnoreCase) && !Ask("Replace profile "+n+"?","Replace"))return null;
   var data=new Map{{"where",Modes[i]},{"countries",include},{"exclude",skip},{"relay",new Map{{"only",allow},{"exclude",block}}},
    {"privacy",privacy.IsChecked==true},{"test",test.IsChecked==true},{"strict",strict.IsChecked==true},{"separate",split.IsChecked==true}};
   if(first!="")((Map)data["relay"])["id"]=first;
   var profileDns=dnsField.Read();if(profileDns!=null)data["dns"]=profileDns;
   if(mine){SaveMine(data);stored=fields();return Mine;}
   Registry.SetValue(@"HKEY_CURRENT_USER\"+Profiles,n,Json.Serialize(data));
   Note("Saved "+n);EditProfile(n);return n;
  };
  fields=()=>string.Join("\n",new object[]{title.Text.Trim(),mode.SelectedIndex,avoid.Raw,countries.Raw,excluded.Raw,only.Raw,deny.Raw,entry.Id(),split.IsChecked,strict.IsChecked,privacy.IsChecked,test.IsChecked,dnsField.Raw});
  stored=fields();
  editor=new Editor{Auto=mine,Look=fields,Name=name,Changed=()=>fields()!=stored,Save=save};
  if(mine){
   Btn(actions,"Save as profile",()=>{if(MayLeave())EditProfile("",-1,MineNow());});
   Btn(actions,"Connect",()=>{save();Remember(Mine);Connect(Mine,false,false);},true).Margin=new Thickness(0);
   return;
  }
  Btn(actions,"Save profile",()=>save(),true);
  Btn(actions,"Save & connect",()=>{var n=save();if(n!=null){Remember(n);Connect(n,false,false);}});
  if(name!="")Btn(actions,"Delete",()=>{
   if(!Ask("Delete "+name+"? Networks, programs and schedules that use it no longer will.","Delete",true))return;
   foreach(var rules in new[]{"Networks","AppProfiles","Schedules"})if(Value(rules)!="")Save(rules,Without(Value(rules),name));
   using(var key=Registry.CurrentUser.OpenSubKey(Profiles,true)){key.DeleteValue(name);}
   if(Value("LastProfile").Trim('"')==name)Remember(Own());
   editor=null;EditProfile("");Note("Deleted "+name);
  });
  ((Button)actions.Children[actions.Children.Count-1]).Margin=new Thickness(0);
 }
 // Rules for networks, programs and times, without those that use a profile.
 static List<Map> Without(string rules,string profile){return Rows(rules).Where(x=>!S(x,"profile").Equals(profile,StringComparison.OrdinalIgnoreCase)).ToList();}
 static void Empty(Panel p,string glyph,string title,string hint){
  var box=Box(p);
  Gap(box,17);
  Icon(box,glyph,Accent,27).HorizontalAlignment=HorizontalAlignment.Center;Gap(box);
  Text(box,title,17,White,true).TextAlignment=TextAlignment.Center;
  Gap(box,4);Text(box,hint,13,Muted).TextAlignment=TextAlignment.Center;Gap(box,17);
 }
 void Networks(){
  var box=Box(content);
  Text(box,"Current Windows network",14,Muted,true);
  networkLabel=Text(box,S(state,"network","Waiting for a network…"),23,White,true);
  Hint(box,"Link a profile to this network and it applies each time this PC joins.");
  Gap(box);
  var row=Add(box,new DockPanel());
  var right=Line(row);DockPanel.SetDock(right,Dock.Right);
  var select=Named(Choice(row,Names()),"Profile for this network");
  var bind=Btn(right,"Link profile",()=>{
   var network=S(state,"network");if(network=="" || select.SelectedIndex<0)throw new Exception("Wait for a network and choose a saved profile.");
   var n=select.SelectedItem.ToString();
   if(!Ask("Link "+n+" to "+network+"? It applies now, and each time this PC joins that network. This can reconnect the VPN.","Link profile"))return;
   var list=Rows(Value("Networks"));list.RemoveAll(x=>S(x,"network")==network);
   list.Add(new Map{{"network",network},{"profile",n}});Save("Networks",list);Open(2);
  },true);bind.Margin=new Thickness(0);
  if(select.Items.Count==0){bind.IsEnabled=false;select.Items.Add("No profiles saved");select.SelectedIndex=0;select.IsEnabled=false;Btn(Line(box),"Create profile",()=>Open(1)).Margin=new Thickness(0,12,0,0);}
  var bindings=Rows(Value("Networks"));
  if(bindings.Count>0)Label(box,"Linked networks");
  foreach(var entry in bindings){
   var item=entry;string network=S(item,"network");
   var forget=Btn(Entry(box,network+"  →  "+S(item,"profile"),network==S(state,"network")?"This network":"Applies when this PC joins"),"Forget",()=>{bindings.Remove(item);Save("Networks",bindings);Open(2);});
   forget.Margin=new Thickness(0);Named(forget,"Forget "+network);
  }
  GuardCard();
 }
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
 static string Rate(Map m,string k,bool unit){return m==null || Val(m,k)==null?"—":S(m,k)+(unit?" Mbps":"");}
 static string Ms(Map m,string k){return Val(m,k)==null?"—":S(m,k)+" ms";}
 static Grid Header(Panel p,string[] cells,bool heading=true){
  var g=Add(p,new Grid{Margin=new Thickness(0,7,0,7)});
  for(int i=0;i<cells.Length;i++){
   g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(i==1?2.6:i==0?1.45:1,GridUnitType.Star)});
   var t=Text(g,cells[i],heading?12:13,heading || cells[i]=="—"?Muted:White,heading);
   t.Margin=new Thickness(0,0,5,0);Grid.SetColumn(t,i);
  }
  Add(p,new Border{Height=1,Background=B("#333335")});return g;
 }
 // Built once. New samples change the figures and bars where they are, so scrolling, focus and tooltips stay put.
 StackPanel weekHost,hourRows,reachRows;TextBlock[] latencyFacts;Border[] latencyBars;TextBlock historyFrom;string weekLook,hourLook,reachLook;
 void History(){
  weekHost=Add(content,new StackPanel());weekLook=hourLook=reachLook=null;latencyBars=null;
  if(RouteData().Count==0){
   Empty(content,"\uE81C","No route history yet","Keep Stream Deck or the app open while connected. The monitor samples your route every 20 seconds.");
   Btn(Line(content),"Back to overview",()=>Open(0));UpdateHistory();return;
  }
  var box=Box(content);
  Text(box,"Tunnel latency",17,White,true);
  Gap(box,15);
  var metrics=Columns(box,3);
  latencyFacts=new[]{Metric(metrics,"\uE9D9","Average"),Metric(metrics,"\uE74B","Lowest"),Metric(metrics,"\uE74A","Highest")};Gap(box,10);
  Hint(box,"Latest 60 samples, collected every 20 seconds. Amber marks a failed check.");
  var chart=Columns(box,60);chart.Gap=0;chart.Height=92;chart.Margin=new Thickness(0,14,0,8);
  latencyBars=Enumerable.Range(0,60).Select(i=>Add(chart,new Border{VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(1,0,1,0),CornerRadius=new CornerRadius(2)})).ToArray();
  var axis=Add(box,new DockPanel());
  var latest=Mono(axis,"Latest",Muted,12);DockPanel.SetDock(latest,Dock.Right);
  historyFrom=Mono(axis,"",Muted,12);
  HourCard();
  var table=Box(content);
  Text(table,"Route reliability",17,White,true);Hint(table,"Up to 720 samples on this PC. Failed counts checks that got no answer.");Gap(table);
  Header(table,new[]{"Countries","Relay → exit","Average","Samples","Failed"});
  reachRows=Add(table,new StackPanel());
  Gap(table,14);
  Btn(Line(table),"Clear route data",()=>{if(Ask("Clear all route data? This removes route samples, benchmark results, daily summaries, exit times and entry server times. It cannot be undone.","Clear data",true)){foreach(var k in new[]{"RouteSamples","Benchmarks","Days","ExitHours","EntryTimings"})Save(k,new object[0]);Open(4);}});
  UpdateHistory();
 }
 void UpdateHistory(){
  historyTime=Num(state,"sampleAt");
  string days=Value("Days");if(days!=weekLook){weekLook=days;weekHost.Children.Clear();WeekCard(weekHost);}
  var data=RouteData();
  if(data.Count==0 || latencyBars==null){if(data.Count>0 || latencyBars!=null)Open(4);return;}
  var last=data.Take(60).ToList();
  var points=last.Where(x=>Val(x,"ms")!=null).Select(x=>Num(x,"ms")).ToArray();
  latencyFacts[0].Text=points.Length==0?"—":Math.Round(points.Average())+" ms";
  latencyFacts[1].Text=points.Length==0?"—":points.Min()+" ms";
  latencyFacts[2].Text=points.Length==0?"—":points.Max()+" ms";
  double max=Math.Max(50,last.Max(x=>Num(x,"ms")));
  for(int i=0;i<60;i++){
   var bar=latencyBars[59-i];bar.Visibility=i<last.Count?Visibility.Visible:Visibility.Hidden;
   if(i>=last.Count)continue;
   var x=last[i];long ms=Num(x,"ms");
   bar.Background=B(ms>0?Accent:Amber);bar.Height=ms>0?Math.Max(4,90*ms/max):6;bar.ToolTip=S(x,"relay")+" → "+S(x,"exit")+" · "+Ms(x,"ms");
  }
  historyFrom.Text=Stamp(last[last.Count-1],"time");
  FillHours();
  var routes=data.GroupBy(x=>S(x,"relay")+" → "+S(x,"exit")).Select(g=>{
   var ok=g.Where(z=>Val(z,"ms")!=null).ToList();
   return new[]{S(g.First(),"entry")+" → "+S(g.First(),"country"),g.Key,ok.Count>0?Math.Round(ok.Average(z=>Num(z,"ms")))+" ms":"—",g.Count().ToString(),(g.Count()-ok.Count).ToString()};
  }).ToList();
  string look=string.Join("|",routes.Select(r=>r[1]));
  if(look!=reachLook){reachLook=look;reachRows.Children.Clear();foreach(var r in routes)Header(reachRows,r,false);return;}
  var lines=reachRows.Children.OfType<Grid>().ToList();
  for(int i=0;i<routes.Count;i++)for(int k=0;k<5;k++){var t=(TextBlock)lines[i].Children[k];t.Text=routes[i][k];t.Foreground=B(t.Text=="—"?Muted:White);}
 }
 void Firewall(){
  KillCard();
  var b=Box(content);
  Text(b,"Blocked first-hop servers",17,White,true);
  Hint(b,"Windows Firewall stops Obscura from using first-hop servers you have ruled out. This also affects the official Obscura app, and stays on after you disconnect.");
  Gap(b);
  var limits=Columns(b,3);
  Metric(limits,"\uE73E","Allowed countries").Text=CountryNames(S(policy,"only"),"Any");
  Metric(limits,"\uE711","Avoided countries").Text=CountryNames(S(policy,"exclude"),"None");
  Metric(limits,"\uE968","Entry server").Text=S(policy,"relay")!=""?S(policy,"relay"):S(policy,"skip")!=""?"Not "+S(policy,"skip").Replace(",",", ")+" for now":"Fastest";
  Gap(b);
  var actions=Line(b);
  foreach(string m in new[]{"inspect","refresh","reset"}){
   Btn(actions,m=="inspect"?"Check blocked servers":m=="refresh"?"Update server list":"Restore defaults",()=>{
    if(m=="reset" && !Ask("Restore the defaults? This unblocks every first-hop server, and turns off different countries and strict mode.","Restore"))return;
    Send(new Map{{"action","firewall"},{"mode",m}});
   },m=="inspect");
  }
  var report=Parse(Value("FirewallReport"));
  if(report.Count==0){var none=Text(b,"Not checked yet. Check blocked servers to see which ones Obscura cannot use.",13,Muted);none.Margin=new Thickness(0,12,0,0);return;}
  var table=Box(content);
  Text(table,Yes(report,"enabled")?"Blocking is on":"Nothing is blocked",16,White,true);
  if(Num(report,"time")>0)Hint(table,"Checked "+Stamp(report,"time"));
  var ips=Val(report,"addresses") as object[]??new object[0];
  var list=Rows(Json.Serialize(Val(report,"blocked")));
  Header(table,new[]{"Server","Address","City","Country","Blocked"});
  foreach(var x in list)Header(table,new[]{S(x,"id"),S(x,"ip"),S(x,"city"),S(x,"country").ToUpperInvariant(),Yes(x,"listed")?"Yes":"Missing"},false);
  foreach(var ip in ips.Where(ip=>!list.Any(x=>S(x,"ip")==ip.ToString())))Hint(table,"Old address, no longer in use   "+ip);
 }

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
  window.PreviewKeyDown+=(o,e)=>{if(e.Key==System.Windows.Input.Key.K && System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control){e.Handled=true;Safe(Search);}};
  Find<Button>("Search").Click+=(o,e)=>Safe(Search);
  content=Find<StackPanel>("ContentArea");notice=Find<TextBlock>("Notice");setup=Find<Button>("Setup");cancel=Find<Button>("Cancel");
  using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("brand.png")){
   var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();
   Find<Image>("Brand").Source=bitmap;
  }
  var nav=Find<StackPanel>("Nav");
  for(int i=0;i<Groups.Length;i++){
   int target=Groups[i][0];
   var btn=Btn(nav,"",()=>Open(target));places[i]=btn;btn.ToolTip=PlaceHints[i];btn.Style=(Style)window.FindResource("NavItem");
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
  Safe(()=>{var taken=ApplyShortcuts();if(taken.Count>0)Note(string.Join(" and ",taken)+(taken.Count>1?" are":" is")+" used by another program. Change it on the Automation page.",true);});
  // The folder may have moved since this was turned on.
  if(StartsWithWindows())StartWithWindows(true);
  Find<Button>("Tray").Click+=(o,e)=>window.Hide();Find<Button>("Mini").Click+=(o,e)=>Safe(()=>ShowMini(true));
  var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
  timer.Tick+=(o,e)=>{if(!Resting())Safe(Tick);};WatchFiles();
  window.IsVisibleChanged+=(o,e)=>{if(Seen)Safe(UpdatePage);};window.StateChanged+=(o,e)=>{if(Seen)Safe(UpdatePage);};
  app.SessionEnding+=(o,e)=>exiting=true;                // Never hold up a shutdown.
  window.Closing+=(o,e)=>{
   Safe(KeepPlace);
   if(exiting)return;
   if(Value("CloseToTray")=="1"){e.Cancel=true;window.Hide();return;}
   bool leave=false;Safe(()=>leave=MayLeave());e.Cancel=!leave;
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
#if PREVIEW
 const string SampleDevices="{\"success\":true,\"body\":{\"devices\":[{\"PK\":\"2bmen1byrpr\",\"name\":\"Windows PC\",\"resolvers\":{\"uid\":\"2bmen1byrpr\"},\"profile\":{\"PK\":\"x\",\"name\":\"Everyday\"}},{\"PK\":\"bad/../id\",\"name\":\"Bad\"}]}}";
 static void Must(bool ok,string what){if(!ok)throw new Exception("Check failed: "+what);}
 static void Refused(Action a,string what){try{a();}catch{return;}throw new Exception("Check failed, accepted: "+what);}
 // Logic with no window of its own. The preview build stops here if any of it breaks.
 static void Checks(){
  Must(CleanId("nextdns"," https://dns.nextdns.io/ABCDEF/pc ")=="abcdef" && CleanId("controld","https://dns.controld.com/abcd1234")=="abcd1234","IDs from a pasted address");
  Refused(()=>CleanId("nextdns","12345"),"short ID");Refused(()=>CleanId("controld","ab cd;"),"ID with symbols");
  Must(Kinds.All(k=>Suggested(k.Split(':')[0]).Count>=2) && Presets.Concat(Retired).All(c=>KindName(c.Kind)!="") && Presets.All(c=>HomeOf(c.Id)!="" && Brands.Any(h=>h.Id==BrandOf(c.Id))),"the providers and their filters");
  Must(CheckSpread(new[]{"dnssb","quad9"})=="dnssb,quad9" && SpreadIds().Length==4 && SpreadIds().All(x=>Variant(x).Kind=="none"),"spread providers");
  Refused(()=>CheckSpread(new[]{"dnssb"}),"one provider to spread over");
  Must(Known("controld-hagezi-pro") && Known("nextdns") && !Known("dnsforge") && !Known("") && NameOf("controld")=="Control D Premium","known DNS choices");
  // One entry per provider. Free or Premium and what to block follow, and a provider from 1.1.0 is only there where it is in use.
  Func<string,DnsPick> pickOf=id=>{var p=new StackPanel();return new DnsPick(p,p,id,"DNS",true);};
  foreach(var c in Presets.Concat(Retired).Concat(Brands))Must(pickOf(c.Id).Id==c.Id && pickOf(c.Id).List.SelectedIndex>=0,"choosing "+c.Id);
  var plan=pickOf("controld-hagezi-pro");Must(plan.List.Items.Count==Brands.Length && pickOf("dns4eu").List.Items.Count==Brands.Length+1 && pickOf("gone").Id=="obscura","the DNS list");
  plan.Show("controld");Must(plan.Id=="controld","Premium");plan.Show("cloudflare-family");Must(plan.Id=="cloudflare-family" && plan.About.Contains("adult"),"another provider's filter");
  var devices=Endpoints("controld",SampleDevices);
  Must(devices.Count==1 && S(devices[0],"id")=="2bmen1byrpr" && S(devices[0],"profile")=="Everyday","Control D endpoints");
  var profiles=Endpoints("nextdns","{\"data\":[{\"id\":\"c2ke6a\",\"role\":\"owner\",\"name\":null}]}");
  Must(profiles.Count==1 && S(profiles[0],"name")=="Unnamed","NextDNS profiles");
  Must(Endpoints("controld","<html>").Count==0,"unexpected account answer");
  var good=Parse("{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"FR\",\"relay\":{\"only\":\"\",\"exclude\":\"FR\"},\"privacy\":true,\"test\":false,\"dns\":{\"provider\":\"nextdns\",\"id\":\"abcdef\",\"device\":\"My PC\"},\"extra\":1}");
  var text=BackupText(new[]{new KeyValuePair<string,Map>("Travel",good)},Favourites(),k=>k=="SlowPercent"?"70":k=="AppProfiles" || k=="Schedules" || k=="Hotkeys"?Value(k):"");
  var b=ReadBackup(text);var back=(Map)b.Profiles["Travel"];
  Must(b.Skipped==0 && b.Favourites.Count==2 && S(b.Settings,"SlowPercent")=="70" && !back.ContainsKey("extra") && Rows(S(b.Settings,"Schedules")).Count==2 && Rows(S(b.Settings,"AppProfiles")).Count==2 && S(b.Settings,"Hotkeys").Contains("Ctrl+Alt+H") && S((Map)back["dns"],"id")=="abcdef","backup round trip");
  var bad=ReadBackup(text.Replace("\"Travel\"","\"bad name\"").Replace("mullvad-ie","../ie").Replace("\"70\"","\"999\"").Replace("Ctrl+Alt+H","Ctrl+C").Replace("game.exe","game.bat"));
  Must(bad.Profiles.Count==0 && bad.Skipped==3 && bad.Favourites.Count==1 && !bad.Settings.ContainsKey("SlowPercent") && !S(bad.Settings,"Hotkeys").Contains("+C") && Rows(S(bad.Settings,"AppProfiles")).Count==1,"bad backup entries");
  Must(ReadBackup(text.Replace("\"provider\":\"nextdns\"","\"provider\":\"network\"")).Profiles.Count==0,"profile with outside DNS");
  Refused(()=>ReadBackup("{\"app\":\"Other\"}"),"foreign file");
  // Automation: the same rules the engine applies.
  foreach(var fine in new[]{"Ctrl+Alt+H","Ctrl+Shift+5","Ctrl+F9","Win+Alt+Z"})Must(Keys(fine)!=null,"shortcut "+fine);
  foreach(var wrong in new[]{"H","Ctrl+C","Shift+F4","Alt+F4","Ctrl+Ctrl+H","Ctrl+Alt+F12","Ctrl+Alt+","Ctrl+Alt+Delete",""})Must(Keys(wrong)==null,"shortcut accepted: "+wrong);
  Must(Keys("Ctrl+Alt+H")[0]==3 && Keys("Ctrl+Alt+H")[1]==72,"shortcut codes");
  Must(Shortcuts("{\"connect\":\"Ctrl+Alt+H\",\"fresh\":\"Ctrl+Alt+H\",\"evil\":\"Ctrl+Alt+K\"}").Count==1,"duplicate shortcut");
  var screens=new Rect(0,0,2560,1440);
  Must(Spot("100,80,1200,800,1",screens,920,690)[4]==1 && Spot("2500,1400,1200,800,0",screens,920,690)==null && Spot("-3000,80,1200,800,0",screens,920,690)==null && Spot("100,80,300,200,0",screens,920,690)[2]==920 && Spot("0,0,9000,9000,0",screens,920,690)[2]==2560 && Spot("x",screens,920,690)==null && Spot("",screens,920,690)==null,"window place");
  var day=new DateTime(2026,12,22,12,0,0);Func<double,object> at=x=>(object)new DateTimeOffset(day.AddDays(x)).ToUnixTimeMilliseconds();
  Must(Subscription(new Map{{"signedIn",true},{"until",at(20)}},day)=="Subscription ends on 11 January 2027." && Subscription(new Map{{"signedIn",true},{"until",at(2)},{"renews",at(2)}},day).StartsWith("Subscription renews on") && Subscription(new Map{{"signedIn",true},{"until",at(-2)}},day).StartsWith("Subscription ended") && Subscription(new Map{{"signedIn",false}},day)=="Obscura is not signed in." && Subscription(new Map(),day)=="","subscription text");
  Must(EndsSoon(new Map{{"until",at(2)}},day)!="" && EndsSoon(new Map{{"until",at(2)},{"renews",at(2)}},day)=="" && EndsSoon(new Map{{"until",at(9)}},day)=="" && EndsSoon(new Map(),day)=="","subscription warning");
  Func<string,Map> net=s=>new Map{{"state",s},{"network","Home"}};var linked=net("disconnected");linked["networkProfile"]="Work";var held=net("disconnected");held["killSwitch"]="blocking";
  Must(StartStep(true,false,false,net("disconnected"))=="connect" && StartStep(false,false,false,net("disconnected"))=="wait" && StartStep(true,true,false,net("disconnected"))=="wait" && StartStep(true,false,false,new Map())=="wait" && StartStep(true,false,false,new Map{{"state","disconnected"}})=="wait","connect on start, waiting");
  Must(StartStep(true,false,false,net("connected"))=="stop" && StartStep(true,false,false,net("connecting"))=="stop" && StartStep(true,false,true,net("disconnected"))=="stop" && StartStep(true,false,false,linked)=="stop" && StartStep(true,false,false,held)=="stop","connect on start, stopping");
  var wait=new HashSet<string>();Flip(wait,"tcp");Must(wait.Count==1,"change waiting");Flip(wait,"tcp");Must(wait.Count==0,"change switched back");Flip(wait,"rotateKey");Flip(wait,"rotateKey");Must(wait.Count==1,"key rotated twice");
  Func<string,Map> on53=s=>Parse("{\"state\":\"connected\",\"network\":\"Cafe\",\"relay\":\"BRU-001\""+s+"}");
  Must(Port53(on53(",\"port\":53"),"") && !Port53(on53(",\"port\":53"),"Cafe|BRU-001") && Port53(on53(",\"port\":53"),"Home|BRU-001") && !Port53(on53(",\"port\":443"),"") && !Port53(on53(""),""),"port 53 warning");
  var made=Parse("{\"exit\":\"x1\",\"profile\":\"Work\"}");var known=new[]{"Travel","Work"};
  Must(UsedProfile(made,"x1",false,"Travel",known)=="Work" && UsedProfile(made,"x1",true,"Travel",known)=="Travel" && UsedProfile(made,"x2",false,"Travel",known)=="Travel" && UsedProfile(made,"x1",false,"",new[]{"Travel"})=="" && UsedProfile(new Map(),"",false,"",known)=="","profile for a new exit");
  Func<string,Map> kill=s=>Parse("{\"state\":\"connected\",\"killSwitch\":\"off\""+s+"}");
  Must(TipKill(kill(""),"") && !TipKill(kill(""),"0") && !TipKill(kill(""),"\"0\"") && !TipKill(kill(",\"dns\":{\"provider\":\"network\"}"),"") && !TipKill(Parse("{\"state\":\"connected\",\"killSwitch\":\"on\"}"),"") && !TipKill(Parse("{\"state\":\"disconnected\",\"killSwitch\":\"off\"}"),""),"kill switch tip");
  Must(EntryAllowed("BE","","") && EntryAllowed("BE","BE,NL","FR") && !EntryAllowed("BE","NL","") && !EntryAllowed("BE","","BE") && EntryAllowed("","NL",""),"entry server country");
  var servers=EntryServers("[{\"id\":\"BRU-001\",\"city_name\":\"Brussels\",\"country_code\":\"be\"},{\"id\":\"bad id\",\"city_name\":\"X\",\"country_code\":\"be\"}]");
  Must(servers.Count==1 && servers[0].Text=="Belgium, Brussels  ·  BRU-001" && EntryServers("<html>").Count==0,"entry server list");
  var pin=Parse("{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\",\"id\":\"BRU-001\"},\"privacy\":true,\"test\":false}");
  Must(S((Map)CleanProfile(pin)["relay"],"id")=="BRU-001","entry server in a backup");((Map)pin["relay"])["id"]="a b";Must(CleanProfile(pin)==null,"bad entry server in a backup");
  // 1.3.0: the hop buttons, latency line, job steps and entry server times.
  Must(EntryWarns(new Map{{"killSwitch","off"}},"") && EntryWarns(new Map{{"killSwitch","ready"}},"") && !EntryWarns(new Map{{"killSwitch","on"}},"") && !EntryWarns(new Map{{"killSwitch","off"}},"0"),"entry server warning");
  var timed=EntryServers("[{\"id\":\"BRU-001\",\"city_name\":\"Brussels\",\"country_code\":\"be\"},{\"id\":\"PAR-002\",\"city_name\":\"Paris\",\"country_code\":\"fr\"}]",EntryTimes("[{\"id\":\"par-002\",\"ms\":14},{\"id\":\"a b\",\"ms\":1},{\"id\":\"BRU-001\"}]"));
  Must(timed[0].Id=="PAR-002" && timed[0].Text.EndsWith("PAR-002  ·  14 ms") && !timed[1].Text.Contains(" ms"),"entry server times");
  var lately=Rows("[{\"relay\":\"A\",\"exit\":\"x\",\"ms\":30},{\"relay\":\"A\",\"exit\":\"x\",\"ms\":null},{\"relay\":\"A\",\"exit\":\"x\",\"ms\":20},{\"relay\":\"B\",\"exit\":\"x\",\"ms\":99},{\"relay\":\"A\",\"exit\":\"x\",\"ms\":98}]");
  var line=Recent(lately,"A","x");Must(line.Length==3 && line[0]==20 && double.IsNaN(line[1]) && line[2]==30 && Recent(lately,"C","x").Length==0,"recent latency");
  int stepAt;Must(JobSteps(new Map{{"stage","connecting"},{"entry",true}},false,out stepAt).Length==2 && stepAt==1 && JobSteps(new Map{{"stage","test"}},false,out stepAt).Length==3 && stepAt==1 && JobSteps(new Map{{"stage","ping"}},false,out stepAt).Length==2 && stepAt==0,"job steps");
  Must(Tell(Parse("{\"k\":\"entry\",\"t\":1,\"city\":\"Paris\",\"server\":\"PAR-002\",\"why\":\"app\"}"))[1]=="New entry server in Paris","new entry in the timeline");
  Must(NavOrder.Length==Pages.Length-1 && NavOrder.Distinct().Count()==NavOrder.Length && GroupOf(WelcomePage)<0 && PlaceNames.Length==Groups.Length,"every page has one place");
  // My settings
  var fresh=Fresh();Must(CleanProfile(fresh)!=null && Also(fresh,false)=="" && Shown("")==AnyExit && Shown("my-settings")==MineTitle && Shown("Work")=="Work","untouched settings");
  var abroad=Parse("{\"where\":\"Exclude\",\"countries\":\"\",\"exclude\":\"FR,US\",\"relay\":{\"only\":\"\",\"exclude\":\"FR,US\",\"id\":\"BRU-001\"},\"privacy\":true,\"test\":false,\"strict\":true}");
  var single=WithRoute(abroad,2);Must(S(single,"where")=="International" && S((Map)single["relay"],"exclude")=="" && S((Map)single["relay"],"id")=="BRU-001" && S(single,"exclude")=="FR,US" && Yes(single,"strict") && S(abroad,"where")=="Exclude","leaving a rule for both hops");
  var both=WithRoute(single,0);Must(S((Map)both["relay"],"exclude")=="FR,US" && CleanProfile(both)!=null,"a rule for both hops covers the first hop");
  Must(NeedsCountries(fresh,1) && NeedsCountries(fresh,4) && !NeedsCountries(fresh,0) && !NeedsCountries(abroad,1),"routes that need a country");
  Must(!((Map)WithEntry(abroad,"")["relay"]).ContainsKey("id") && S((Map)WithEntry(fresh,"PAR-002")["relay"],"id")=="PAR-002","entry server in my settings");
  bool refused=false;try{CheckEntry("PAR-002","FR",abroad);}catch(Exception){refused=true;}Must(refused,"entry server in an avoided country");CheckEntry("BRU-001","BE",abroad);
  Must(Also(abroad,true).Contains("Strict mode") && Also(abroad,true).Contains("BRU-001") && !Also(abroad,false).Contains("BRU-001"),"what a profile does");
  Must(CleanTime("8:05")=="08:05","time");Refused(()=>CleanTime("24:00"),"time 24:00");
  Must(AppRules("[{\"app\":\"a.exe\",\"profile\":\"P\"},{\"app\":\"..\\\\a.exe\",\"profile\":\"P\"},{\"app\":\"b.exe\",\"profile\":\"bad name\"}]").Count==1,"program rules");
  Must(SchedulesIn(Value("Schedules")).Count==2 && SchedulesIn(Value("Schedules").Replace("controld-family","network").Replace("08:30","8:30")).Count==0,"schedules");
  var kept=Without("[{\"app\":\"a.exe\",\"profile\":\"Work\"},{\"app\":\"b.exe\",\"profile\":\"Home\"},{\"kind\":\"dns\",\"provider\":\"quad9\"}]","work");
  Must(kept.Count==2 && S(kept[0],"app")=="b.exe","rules of a deleted profile");
  Must(DaysText("1111100")=="Weekdays" && DaysText("1010000")=="Mon, Wed","days");
  Must(RouteMap.Land(2.3,48.8) && RouteMap.Land(-100,40) && RouteMap.Land(134,-25) && RouteMap.Land(494,-25) && !RouteMap.Land(-35,45) && !RouteMap.Land(51,40),"map outlines");
  var places=RouteMap.Cities(SampleCities);
  Must(places.Count==6 && Math.Abs(RouteMap.Country(places,"GB").Lat-52.5)<.1 && RouteMap.Country(places,"XX")==null,"map places");
  var week=LastDays(Rows(Value("Days")),DateTime.Today);
  Must(week.Count==7 && Real(week[0],"up")==0 && Real(week[6],"up")==20000 && TopExits(week)[0].Key=="nl-ams-wg-006","weekly summary");
  var parts=ByHour(Rows(Value("ExitHours")));
  Must(parts.Count==2 && SlowPart(parts[0].Value,5) && !SlowPart(parts[0].Value,1),"exits by time of day");
  Must(CleanSite(" HTTPS://www.Example.com/a?b=1 ")=="www.example.com" && CleanSite("bücher.example")=="xn--bcher-kva.example","site names");
  foreach(var no in new[]{"","localhost","192.168.1.1","router.lan","ftp://example.com","[::1]","a b.com","-x.com"}){var x=no;Refused(()=>CleanSite(x),"site "+x);}
  Must(HasAddress("{\"Status\":0,\"Answer\":[{\"type\":5,\"data\":\"a.b\"},{\"type\":1,\"data\":\"93.184.216.34\"}]}") && !HasAddress("{\"Status\":0,\"Answer\":[{\"type\":1,\"data\":\"0.0.0.0\"}]}") && !HasAddress("{\"Status\":3}"),"DNS answers");
  var d=new Desktop();
  foreach(var c in new[]{"filter|look:0,1,1,0,","no address|info:0,0,1,0,","not answering|look:0,0,0,0,","certificate|look:1,0,0,0,cert","does not answer|look:1,0,0,0,silent,1","not working|look:1,0,0,0,silent,0","refusing|look:1,0,0,403,","problems|look:1,0,0,503,","answers from|ok:1,0,0,404,"}){
   var want=c.Split(':')[0].Split('|');var v=c.Split(':')[1].Split(',');
   var f=d.Judge("a.example",new SiteFacts{Dns=v[0]=="1",Other=v[1]=="1",OtherAsked=v[2]=="1",Code=int.Parse(v[3]),Fail=v[4],Internet=v.Length>5 && v[5]=="1"});
   Must(f.Title.Contains(want[0]) && f.Level==want[1],"site verdict "+c+" gave "+f.Title);
  }
  Must(Verdict(d.Privacy(PrivacyReport()))=="Everything checked is private" && Verdict(d.Privacy(Parse("{\"mullvad\":true,\"dnsOk\":false,\"checked\":1,\"ipv6\":\"leak\"}")))=="2 things to look at","privacy verdict");
  var told=ReadEvents(new[]{"{\"k\":\"drop\",\"t\":1}","garbage","{\"k\":\"new\",\"t\":2}","{\"k\":\"connected\",\"t\":3,\"city\":\"Oslo\",\"why\":\"rotate\",\"about\":\"1\"}"});
  Must(told.Count==3 && Tell(told[0])[1]=="Connected to Oslo" && Tell(told[0])[2]=="Changes exit every hour" && Tell(told[1])==null && Tell(told[2])[0]=="look","timeline");
  var hits=new[]{"Connect to Netherlands|NL country","Networks|","Kill switch|block internet"}.Select(x=>new Hit{Title=x.Split('|')[0],About="",Words=x.Split('|')[1]}).ToList();
  Must(Match(hits,"net")[0].Title=="Networks" && Match(hits,"net").Count==2 && Match(hits,"conn nether").Count==1 && Match(hits,"internet")[0].Title=="Kill switch" && Match(hits,"zzz").Count==0,"search");
  Must(CleanProfile(WelcomeProfile("apart"))!=null,"welcome profile");
  Must(Heading("Delete A? It goes.")[1]=="It goes." && Heading("First\n\nSecond?")[0]=="First" && Heading("Only")[1]=="","question heading");
  string log="**********************\r\nUsername: PC\\jane\r\n**********************\r\nHome country  France (FR)\r\nconnected via relay PAR-001 (Paris) to exit nl-ams-wg-006 at 10:20:30\r\nC:\\Users\\jane\\x 203.0.113.9 2001:db8::1 fe80:1:2:3:4:5:6:7 me@example.com https://dns.nextdns.io/abcdef/pc on HomeWifi\r\n";
  string clean=Scrub(log,new[]{"jane","HomeWifi"});
  foreach(var secret in new[]{"jane","France","PAR-001","Paris","203.0","2001:","fe80","me@","abcdef","HomeWifi"})Must(!clean.Contains(secret),"diagnostics kept "+secret+": "+clean);
  Must(clean.Contains("nl-ams-wg-006") && clean.Contains("10:20:30"),"diagnostics lost useful text: "+clean);
 }
 void Render(){
  preview=true;new Application();Build();Checks();
  state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":31,\"health\":\"ok\",\"ready\":true,\"baseline\":30,\"recent\":31,\"limit\":65,\"failedProbes\":0,\"probeWindow\":5,\"samples\":12,\"obscura\":{\"signedIn\":true,\"active\":true,\"until\":1799000000000,\"renews\":1799000000000,\"quantum\":true,\"padding\":false,\"tcp\":false,\"smallMtu\":false,\"autoConnect\":false,\"lan\":false,\"keyAt\":1797900000000},\"dnsBlock\":{\"ad\":true,\"tracker\":true},\"dns\":{\"provider\":\"controld\",\"name\":\"Control D\",\"id\":\"abcd1234\",\"encrypted\":true,\"servers\":\"76.76.2.22;76.76.10.22\",\"health\":\"ok\"}}");
  notice.Text="Connected   ·   Network: Home";
  for(int i=0;i<Pages.Length+1;i++){
   if(i==Pages.Length){state.Clear();preview=false;notice.Text="Setup pending   ·   You can create profiles now.";}
   Open(i%Pages.Length);
   var root=Find<Grid>("Root");
   foreach(int w in new int[]{1070,900}){
    int h=w==1070?720:680;
    if(currentHero!=null)currentHero.Height=HeroHeight(w==1070?760:720);
    root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
    var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
    image.Render(root);
    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
    using(var stream=File.Create(Path.Combine("backup","preview-"+i+(w==900?"-small":"")+".png")))png.Save(stream);
   }
  }
  // Whole pages that scroll in the window.
  preview=true;state=Parse("{\"state\":\"connected\",\"killSwitch\":\"on\",\"network\":\"Cafe\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"obscura\":{\"signedIn\":true,\"active\":true,\"until\":1799000000000,\"renews\":1799000000000,\"quantum\":true,\"padding\":false,\"tcp\":false,\"smallMtu\":false,\"autoConnect\":false,\"lan\":false,\"keyAt\":1797900000000},\"dnsBlock\":{\"ad\":true},\"dns\":{\"provider\":\"controld\",\"name\":\"Control D\",\"encrypted\":true,\"servers\":\"76.76.2.22;76.76.10.22\",\"health\":\"ok\"}}");
  foreach(int tall in new[]{0,1,2,3,4,5,6,DnsPage,AutoPage,CheckPage,ActivityPage}){
   Open(tall);
   if(tall==DnsPage)ShowEndpoints("controld",Endpoints("controld",SampleDevices));
   var whole=Find<Grid>("Root");whole.Measure(new Size(1070,1500));whole.Arrange(new Rect(0,0,1070,1500));whole.UpdateLayout();
   var full=new RenderTargetBitmap(1070,1500,96,96,PixelFormats.Pbgra32);full.Render(whole);
   var tallPng=new PngBitmapEncoder();tallPng.Frames.Add(BitmapFrame.Create(full));
   using(var stream=File.Create(Path.Combine("backup","preview-tall-"+tall+".png")))tallPng.Save(stream);
  }
  Open(DnsPage);dnsPick.Show("spread");Must(Chosen=="spread" && spreadFields.Visibility==Visibility.Visible,"choosing Spread");
  var list=dnsPick.List;list.ApplyTemplate();var popup=(System.Windows.Controls.Primitives.Popup)list.Template.FindName("PART_Popup",list);var openList=(FrameworkElement)popup.Child;popup.Child=null;
  var listBoard=new Grid{Background=B("#111112")};listBoard.Resources.MergedDictionaries.Add(window.Resources);listBoard.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,window.FontFamily);listBoard.Children.Add(openList);
  listBoard.Measure(new Size(660,400));listBoard.Arrange(new Rect(0,0,660,400));listBoard.UpdateLayout();var listPic=new RenderTargetBitmap(660,400,96,96,PixelFormats.Pbgra32);listPic.Render(listBoard);
  var listPng=new PngBitmapEncoder();listPng.Frames.Add(BitmapFrame.Create(listPic));using(var stream=File.Create(Path.Combine("backup","preview-list.png")))listPng.Save(stream);
  // Search opens a page and scrolls to the setting, so each one must be there.
  foreach(var place in Places){var x=place.Split('|');Open(int.Parse(x[1]));var r=Find<Grid>("Root");r.Measure(new Size(1070,3000));r.Arrange(new Rect(0,0,1070,3000));r.UpdateLayout();Must(Titled(x[0])!=null,"search finds no "+x[0]+" on "+Pages[int.Parse(x[1])]);}
  // A wide window, a question and the tray menu.
  Open(0);var big=Find<Grid>("Root");big.Measure(new Size(1720,900));big.Arrange(new Rect(0,0,1720,900));big.UpdateLayout();
  Action<Visual,int,int,string> snap=(what,w,h,name)=>{var b=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);b.Render(what);var e=new PngBitmapEncoder();e.Frames.Add(BitmapFrame.Create(b));using(var stream=File.Create(Path.Combine("backup","preview-"+name+".png")))e.Save(stream);};
  snap(big,1720,900,"wide");
  var asks=new StackPanel{Background=B("#111112")};asks.Resources.MergedDictionaries.Add(window.Resources);Button no;
  asks.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,window.FontFamily);
  Add(asks,DialogCard("Save your changes to Travel?",false,new[]{"Save","Don't save"},i=>{},out no));
  Add(asks,DialogCard("Delete Travel? Networks linked to it are unlinked too.",true,new[]{"Delete"},i=>{},out no));
  asks.Measure(new Size(508,440));asks.Arrange(new Rect(0,0,508,440));asks.UpdateLayout();snap(asks,508,440,"dialogs");
  System.Windows.Forms.ToolStripManager.Renderer=new MenuLook();
  using(var menu=new System.Windows.Forms.ContextMenuStrip()){
   ready=true;FillTray(menu.Items);menu.PerformLayout();var size=menu.PreferredSize;menu.Size=size;
   using(var pic=new System.Drawing.Bitmap(size.Width,size.Height)){menu.DrawToBitmap(pic,new System.Drawing.Rectangle(0,0,size.Width,size.Height));pic.Save(Path.Combine("backup","preview-tray.png"));}
   ready=false;
  }
  // The guide, search and mini window, then the main pages in light and with larger text.
  Action<string,int,int,int> shoot=(name,index,w,h)=>{
   notice.Text="Connected   ·   Network: Home";Find<System.Windows.Shapes.Ellipse>("FooterDot").Fill=B(Good);
   if(index>=0)Open(index);
   bool fit=h==0;if(fit)h=2600;                              // As tall as the page needs.
   var r=Find<Grid>("Root");r.Measure(new Size(w,h));r.Arrange(new Rect(0,0,w,h));r.UpdateLayout();
   if(fit){h=Math.Max(690,(int)(h-Find<ScrollViewer>("Scroll").ViewportHeight+content.DesiredSize.Height+14));r.Measure(new Size(w,h));r.Arrange(new Rect(0,0,w,h));r.UpdateLayout();}
   snap(r,w,h,name);
  };
  state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":31,\"health\":\"ok\",\"ready\":true,\"baseline\":30,\"recent\":31,\"limit\":65,\"failedProbes\":0,\"probeWindow\":5,\"samples\":12,\"killSwitch\":\"on\",\"network\":\"Home\",\"rotateAt\":"+new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(14.5)).ToUnixTimeMilliseconds()+",\"obscura\":{\"signedIn\":true,\"active\":true,\"until\":1799000000000,\"renews\":1799000000000,\"quantum\":true,\"padding\":false,\"tcp\":false,\"smallMtu\":false,\"autoConnect\":false,\"lan\":false,\"keyAt\":1797900000000},\"dnsBlock\":{\"ad\":true},\"dns\":{\"provider\":\"controld-p2\",\"name\":\"Control D Free\",\"encrypted\":true,\"servers\":\"76.76.2.22;76.76.10.22\",\"health\":\"ok\"}}");
  for(step=0;step<Steps.Length;step++)shoot("welcome-"+(step+1),WelcomePage,1070,720);
  step=Steps.Length-1;tasks=new[]{"Connect","Set DNS","Turn on the kill switch","Check privacy"}.Select(n=>new Task1{Name=n,State="ok"}).ToList();shoot("welcome-done",WelcomePage,1070,900);tasks=null;step=0;
  Action quick=()=>{
   var board=new StackPanel{Background=B("#111112")};board.Resources.MergedDictionaries.Add(window.Resources);board.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,window.FontFamily);
   TextBox field;Add(board,SearchCard(h=>{},out field));field.Text="net";
   var m=Add(board,MiniCard(()=>{},()=>{}));m.Width=400;m.HorizontalAlignment=HorizontalAlignment.Left;
   board.Measure(new Size(608,620));board.Arrange(new Rect(0,0,608,620));board.UpdateLayout();snap(board,608,620,light?"quick-light":"quick");
  };
  quick();
  shoot("doc-main",0,1070,772);
  foreach(var p in new[]{0,1,2,3,4,5,6,DnsPage,AutoPage,CheckPage,ActivityPage})shoot("doc-"+Pages[p].ToLowerInvariant().Replace(" ","-"),p,1070,0);
  Open(CheckPage);ShowAll(siteRows,new[]{Judge("ads.example.com",new SiteFacts{Other=true,OtherAsked=true})});siteName.Text="ads.example.com";shoot("doc-site",-1,1070,0);
  // Spreading: what is in use, another kind of filter, and as small as the window gets.
  Action<string> spreading=n=>{
   var before=state["dns"];state["dns"]=new Map{{"provider","spread"},{"name","Spread over 4 providers"},{"relay","spread"},{"over","DNS.SB, Cloudflare, Control D Free, AdGuard DNS"},{"encrypted",true},{"health","ok"},{"servers","127.0.0.54"}};
   Open(DnsPage);shoot(n,-1,1070,0);Under(spreadFields).OfType<RadioButton>().First(r=>(string)r.Content=="Ads and trackers").IsChecked=true;shoot(n+"-ads",-1,920,0);state["dns"]=before;
  };
  spreading("doc-spread");
  step=1;shoot("doc-welcome",WelcomePage,1070,0);step=0;
  Recolour(true);
  foreach(var p in new[]{0,1,3,4,5,6,DnsPage,AutoPage,CheckPage,ActivityPage,WelcomePage})shoot("light-"+p,p,1070,0);
  shoot("doc-light",0,1070,772);spreading("light-spread");
  quick();
  Recolour(false);zoom=1.5;Scale(Find<Grid>("Root"));
  foreach(var p in new[]{0,3,AutoPage})shoot("large-"+p,p,1380,1000);
  zoom=1;Scale(Find<Grid>("Root"));
  // The map near and far, and the hare at work.
  foreach(var scene in new[]{"near:gb-lon:be-bru:nl-ams:2","far:gb-lon:us-lax:jp-tyo:9"}){
   var p=scene.Split(':');var all=RouteMap.Cities(SampleCities);
   var m=new RouteMap{Width=790,Height=190,Beat=int.Parse(p[4])};all[p[1]].Name="Your country";m.Show(all[p[1]],all[p[2]],all[p[3]]);
   m.Measure(new Size(790,190));m.Arrange(new Rect(0,0,790,190));m.UpdateLayout();
   var bmp=new RenderTargetBitmap(790,190,96,96,PixelFormats.Pbgra32);bmp.Render(m);
   var e=new PngBitmapEncoder();e.Frames.Add(BitmapFrame.Create(bmp));using(var stream=File.Create(Path.Combine("backup","preview-map-"+p[0]+".png")))e.Save(stream);
  }
  // Not connected, and a wide map.
  preview=true;state=Parse("{\"state\":\"disconnected\",\"killSwitch\":\"off\",\"network\":\"Home\"}");shoot("off",0,1070,772);
  // Changed while connected, a named profile's options, and My settings in full.
  state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"port\":50000,\"route\":\"Match\",\"ms\":34,\"ready\":false,\"samples\":2,\"baseline\":30,\"killSwitch\":\"off\",\"dns\":{\"provider\":\"cloudflare\",\"name\":\"Cloudflare\",\"health\":\"ok\"}}");
  picked=true;shoot("apply",0,1070,900);shoot("apply-small",0,900,680);Recolour(true);shoot("apply-light",0,1070,900);ShowBeat(19);shoot("hare-light",-1,1070,900);Recolour(false);picked=false;
  state["route"]="Relay mismatch";shoot("mismatch",0,1070,772);
  Open(1);EditProfile(Mine);shoot("mine",-1,1070,0);editor=null;
  // A job under way: testing exits, a new entry server, and the smallest window.
  foreach(var job in new[]{"test:{\"stage\":\"test\",\"round\":2,\"of\":3,\"server\":\"nl-ams-wg-006\",\"city\":\"Amsterdam\"}","entry:{\"stage\":\"connecting\",\"entry\":true,\"city\":\"Amsterdam\"}","entry-small:{\"stage\":\"connecting\",\"entry\":true,\"city\":\"Amsterdam\"}"}){
   int cut=job.IndexOf(':');string name=job.Substring(0,cut);
   state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":31,\"ready\":true,\"killSwitch\":\"on\"}");
   busy=true;testing=name=="test";lastAction=testing?"connect":"entry";stageNow=Parse(job.Substring(cut+1));runNow=new Map();
   if(name=="entry-small"){shoot("job-"+name,0,900,680);}else shoot("job-"+name,0,1070,772);
  }
  busy=testing=false;lastAction="";Forget();
  // The two warnings, tall enough to show the limit card.
  foreach(var reason in new[]{"loss","latency"}){
   state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":36,\"health\":\"slow\",\"reason\":\""+reason+"\",\"ready\":true,\"baseline\":30,\"recent\":"+(reason=="loss"?"36":"82")+",\"limit\":65,\"failedProbes\":"+(reason=="loss"?"3":"0")+",\"probeWindow\":5,\"samples\":12}");
   if(reason!="loss")state["port"]=53;else{state["killSwitch"]="blocking";state["offer"]=new Map{{"id","1"},{"app","game.exe"},{"profile","Gaming"},{"opened",true}};}
   Open(0);if(reason=="loss"){ShowBeat(19);}
   var page=Find<Grid>("Root");page.Measure(new Size(1070,1120));page.Arrange(new Rect(0,0,1070,1120));page.UpdateLayout();
   var shot=new RenderTargetBitmap(1070,1120,96,96,PixelFormats.Pbgra32);shot.Render(page);
   var file=new PngBitmapEncoder();file.Frames.Add(BitmapFrame.Create(shot));
   using(var stream=File.Create(Path.Combine("backup","preview-"+reason+".png")))file.Save(stream);
  }
 }
#endif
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
