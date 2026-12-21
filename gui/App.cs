using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Net;
using System.Text.RegularExpressions;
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

[assembly:AssemblyVersion("1.0.0.0")]
[assembly:AssemblyProduct("Hopscura")]
[assembly:AssemblyTitle("Hopscura")]
[assembly:AssemblyDescription("Independent companion for Obscura VPN")]
[assembly:AssemblyCompany("Nimloft")]
class Desktop {
 const string HK=@"Software\Hopscura", Profiles=HK+@"\Profiles", OldHK=@"Software\ObscuraTool";
 const string Job="Hopscura";
 const string Accent="#FF7745", Peach="#FFC7B2", Good="#91DDB1", Muted="#B5B2B4", White="#F8F7F6", Amber="#FFC281";
 readonly string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Hopscura");
 readonly string bundle=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"com.nimloft.obscura.sdPlugin","elevated");
 readonly string installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"Hopscura");
 static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
 static readonly string[] Pages={"Overview","Profiles","Networks","Benchmarks","Route history","Firewall"};
 static readonly string[] Icons={"\uE80F","\uE8F1","\uE701","\uE9D9","\uE81C","\uEA18"};
 static readonly string[] Modes={"Abroad","Exclude","International","Local","Countries"};
 Window window;
 StackPanel content;
 TextBlock notice;
 Button setup,cancel;
 Forms.NotifyIcon tray;
 readonly List<Button> tabs=new List<Button>();
 int page=-1;
 Map state=new Map(),status=new Map(),policy=new Map();
 bool ready,busy,installing,waiting;
 bool preview=false;
 long lastMonitor,requested,feedbackUntil,lastStatus;
 string F(string name){return Path.Combine(dir,name);}
 static long Now {get{return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();}}
 static object Val(Map m,string k){object v; return m!=null && m.TryGetValue(k,out v)?v:null;}
 static string S(Map m,string k,string fallback=""){var v=Val(m,k);return v==null?fallback:v.ToString();}
 static bool Yes(Map m,string k){return Equals(Val(m,k),true);}
 static long Num(Map m,string k){long n;return long.TryParse(S(m,k),out n)?n:0;}
 static Map Parse(string raw){try{return Json.Deserialize<Map>(raw)??new Map();}catch{return new Map();}}
 Map Read(string file){try{return Parse(File.ReadAllText(F(file)));}catch{return new Map();}}
#if PREVIEW
 static string Value(string name){return "";}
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
 static string[] Names(){return new string[0];}
#else
 static string[] Names(){using(var key=Registry.CurrentUser.OpenSubKey(Profiles)){return key==null?new string[0]:key.GetValueNames().Where(n=>Regex.IsMatch(n,@"^[a-zA-Z0-9_-]{1,32}$")).OrderBy(n=>n).ToArray();}}
#endif
 static Map Profile(string n){return Parse((string)Registry.GetValue(@"HKEY_CURRENT_USER\"+Profiles,n,""));}
 static Brush B(string c){var b=(SolidColorBrush)new BrushConverter().ConvertFromString(c);b.Freeze();return b;}
 T Find<T>(string n) where T:class{return (T)window.FindName(n);}
 static T Add<T>(Panel p,T t) where T:UIElement{p.Children.Add(t);return t;}
 static TextBlock Text(Panel p,string s,double sz=14,string color=White,bool bold=false){
  return Add(p,new TextBlock{Text=s,FontSize=sz,Foreground=B(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center});
 }
 static StackPanel Box(Panel p,string color="#202022"){
  var inner=new StackPanel();
  Add(p,new Border{Background=B(color),CornerRadius=new CornerRadius(12),BorderBrush=B("#333335"),BorderThickness=new Thickness(1),Padding=new Thickness(23,18,23,19),Margin=new Thickness(0,0,0,14),Child=inner});
  return inner;
 }
 static StackPanel Line(Panel p){return Add(p,new StackPanel{Orientation=Orientation.Horizontal});}
 static UniformGrid Columns(Panel p,int n){return Add(p,new UniformGrid{Columns=n});}
 static void Gap(Panel p,int h=12){Add(p,new Border{Height=h});}
 static void Hint(Panel p,string message){Text(p,message,13,Muted).Margin=new Thickness(0,6,0,4);}
 static void Label(Panel p,string s){Text(p,s,12,Muted,true).Margin=new Thickness(0,9,0,6);}
 static ComboBox Choice(Panel p,IEnumerable<string> options,int i=0){
  var c=Add(p,new ComboBox{Margin=new Thickness(0,0,12,0)});
  foreach(var o in options)c.Items.Add(o); if(i>=0 && i<c.Items.Count)c.SelectedIndex=i;return c;
 }
 static TextBox Input(Panel p,string label,string value=""){Label(p,label);return Add(p,new TextBox{Text=value,Margin=new Thickness(0,0,12,0),MaxLength=180});}
 static CheckBox Check(Panel p,string caption,bool value){return Add(p,new CheckBox{Content=caption,IsChecked=value});}
 Button Btn(Panel p,string title,Action a,bool primary=false){
  var b=Add(p,new Button{Content=title,Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center});
  if(primary){b.Background=B("#FF6025");b.Foreground=B("#180E0B");}
  b.Click+=(o,e)=>Safe(a);return b;
 }
 void Safe(Action a){try{a();}catch(Exception e){Note(e.Message,true);}}
 void Note(string message,bool error=false){notice.Text=message;notice.Foreground=B(error?Amber:Peach);feedbackUntil=Now+7000;}
 bool Ask(string message){return MessageBox.Show(window,message,"Hopscura",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;}
 bool Current(){
  try{
   // The app and the plugin share the helper. Keep one installed by a newer version of either.
   var mine=HelperVersion(bundle);var theirs=HelperVersion(installed);
   if(mine!=null && theirs!=null && theirs>mine)return true;
   return new[]{"run.ps1","Hopscura.cmd"}.All(n=>File.ReadAllBytes(Path.Combine(bundle,n)).SequenceEqual(File.ReadAllBytes(Path.Combine(installed,n))));}
  catch{return false;}
 }
 static Version HelperVersion(string folder){
  var m=Regex.Match(File.ReadAllText(Path.Combine(folder,"run.ps1")),@"Helper version: (\d+\.\d+\.\d+)");
  return m.Success?new Version(m.Groups[1].Value):null;
 }
 // Asks GitHub for the latest release when the app opens and once a day after that. It only tells the user.
 const string Releases="Nimloft/Hopscura/releases/latest";
 long lastUpdateCheck;
 static string NewerRelease(string json,Version current){
  var m=Regex.Match(S(Parse(json),"tag_name"),@"^v?(\d+\.\d+\.\d+)$");
  if(!m.Success)return null;
  return new Version(m.Groups[1].Value)>new Version(current.Major,current.Minor,current.Build)?m.Groups[1].Value:null;
 }
 void CheckForUpdate(){
  if(preview || Value("CheckUpdates")=="0" || Now-lastUpdateCheck<86400000)return;
  lastUpdateCheck=Now;
  var current=Assembly.GetExecutingAssembly().GetName().Version;
  Task.Run(()=>{
   string found=null;
   try{
    ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
    using(var web=new WebClient()){
     web.Headers["User-Agent"]="Hopscura";web.Headers["Accept"]="application/vnd.github+json";
     found=NewerRelease(web.DownloadString("https://api.github.com/repos/"+Releases),current);
    }
   }catch{}
   if(found==null)return;
   window.Dispatcher.BeginInvoke(new Action(()=>{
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
  var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+script+"\" -Source \""+bundle+"\""){
    UseShellExecute=true,Verb="runas",WindowStyle=ProcessWindowStyle.Hidden};
  var process=Process.Start(info);
  installing=true;
  setup.IsEnabled=false;
  var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
  timer.Tick+=(o,e)=>{if(!process.HasExited)return;timer.Stop();installing=false;setup.IsEnabled=true;
   ready=process.ExitCode==0 && Current();process.Dispose();lastMonitor=0;
   Note(ready?"Background helper ready.":"Setup did not finish.",!ready);};
  timer.Start();
 }
 void Send(Map req){
  if(preview)return;
  if(!ready){Note("Set up the background helper first.",true);return;}
  if(busy || Running() || Now-requested<2000)throw new Exception("A VPN task is already running.");
  req["origin"]="desktop";
  var path=F("request.json");
  // A request nobody picked up would block every later one.
  if(File.Exists(path) && Math.Abs((DateTime.UtcNow-File.GetLastWriteTimeUtc(path)).TotalSeconds)>20)File.Delete(path);
  File.Delete(F("cancel"));
  if(File.Exists(path))throw new Exception("Another VPN task is starting. Try again in a moment.");
  using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
  using(var writer=new StreamWriter(stream)){writer.Write(Json.Serialize(req));}
  requested=Now;busy=true;waiting=true;
  try{
   using(var task=Hidden("schtasks.exe","/Run /TN \""+Job+"\"")){
    if(task.WaitForExit(1500) && task.ExitCode!=0)throw new Exception("Unable to start the VPN task. Run setup again.");
   }
  }catch{busy=false;ready=false;waiting=false;File.Delete(path);throw;}
  Note("Starting "+S(req,"action")+"…");
 }
 bool Running(){
  var r=Read("run.json");if(Now-Num(r,"time")>1200000)return false;
  if(Num(r,"done")>0)return Math.Abs(Now-Num(r,"done"))<1500;
  // Windows can give the id of an ended run to another program.
  try{using(var p=Process.GetProcessById((int)Num(r,"pid"))){return p.ProcessName.Equals("powershell",StringComparison.OrdinalIgnoreCase);}}
  catch(ArgumentException){return false;}catch{return true;}
 }
 void Tick(){
  if(preview)return;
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
  busy=Running() || (requested>0 && Now-requested<3500 && Num(Read("run.json"),"time")<requested);
  if(waiting && !File.Exists(F("request.json")))waiting=false;
  if(waiting && Now-requested>15000){waiting=false;File.Delete(F("request.json"));Note("Windows did not start the VPN task. Try again, or restart the PC if it keeps happening.",true);}
  cancel.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
  var st=Read("status.json");
  if(Num(st,"time")>lastStatus && Num(st,"time")>=requested && Now-Num(st,"time")<30000){
   status=st;lastStatus=Num(st,"time");
   string stage=S(st,"stage");
   string msg=S(st,"text",stage+"  "+S(st,"city"));
   if(stage=="test")msg="Measuring "+S(st,"server")+"  ·  "+S(st,"visit")+" of "+S(st,"of");
   if(stage=="leak")msg="Mullvad exit "+(Yes(st,"mullvad")?"confirmed":"unconfirmed")+"   /   DNS "+(Yes(st,"dnsOk")?"expected":"review needed");
   Note(msg,stage=="error");
   if(stage=="firewall" && page==5)Open(5);
   if(stage=="connected" && page==3)Open(3);
  }
  if(Now>feedbackUntil){
   notice.Foreground=B(Muted);
   notice.Text=!ready?"Setup pending   ·   Profiles are available offline.":busy?"VPN task in progress…":
    S(state,"blocked")!=""?"Strict mode disconnected the VPN. "+S(state,"blocked"):
    state.Count==0?"Waiting for the background monitor…":"Monitor active    /    "+S(state,"network","Network unavailable")+"    /    "+S(state,"state");
  }
  if(page==0)UpdateOverview();
  if(page==2 && networkLabel!=null)networkLabel.Text=S(state,"network")==""?"Waiting for a network…":S(state,"network");
  if(page==4 && Num(state,"sampleAt")!=historyTime && Find<ScrollViewer>("Scroll").VerticalOffset==0)Open(4);
 }
 void Open(int index){
  Find<StackPanel>("PageActions").Children.Clear();
  currentHero=null;
  page=index;setup.Visibility=ready || preview || index==0?Visibility.Collapsed:Visibility.Visible;content.Children.Clear();Find<ScrollViewer>("Scroll").ScrollToTop();
  Find<TextBlock>("TitleText").Text=Pages[index];
  for(int i=0;i<tabs.Count;i++){tabs[i].Background=B(i==index?"#3F2922":"#19191B");tabs[i].Foreground=B(i==index?Accent:Muted);}
  switch(index){case 0:Overview();break;case 1:EditProfile("");break;case 2:Networks();break;case 3:Benchmarks();break;case 4:History();break;case 5:Firewall();break;}
 }
 TextBlock link,relay,exit,relayId,exitId,transport,latency,verdict,networkLabel,connectionDetail,relayCode,exitCode;
 TextBlock splitStatus,strictStatus,networkStatus,baseline,limit,health,healthReason,limitExample;
 TextBox slowPercent,slowExtra;
 Button toggle,switchRoute,dns;
 ComboBox selected;
 long historyTime;
 static TextBlock Mono(Panel p,string name,string color=Muted,double size=13){
  var line=Text(p,name,size,color);line.FontFamily=new FontFamily("Consolas");return line;
 }
 static TextBlock Icon(Panel p,string glyph,string color=Accent,double size=16){
  var t=Text(p,glyph,size,color);t.FontFamily=new FontFamily("Segoe MDL2 Assets");return t;
 }
 static TextBlock Metric(Panel p,string glyph,string name){
  var col=Add(p,new StackPanel());
  var line=Line(col);Icon(line,glyph,Peach,14).Margin=new Thickness(0,0,8,0);
  Text(line,name,13,Muted);Gap(col,6);return Text(col,"—",18,White,true);
 }
 static TextBlock Endpoint(Panel p,string number,string title,out TextBlock code,out TextBlock id){
  var hdr=Line(p); Mono(hdr,number,Accent).Margin=new Thickness(0,0,9,0);
  Text(hdr,title,13,Muted,true);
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
 Border routeCard,setupCard;
 static void SetupStep(Panel p,string n,string title,string hint){
  var line=Add(p,new DockPanel{Margin=new Thickness(0,5,0,5)});
  var num=Mono(line,n,Accent,14);num.Margin=new Thickness(0,0,16,0);
  var col=Add(line,new StackPanel());
  Text(col,title,15,White,true);
  Text(col,hint,13,Muted).Margin=new Thickness(0,3,0,0);
 }
 void ResizeHero(object sender,SizeChangedEventArgs args){
  if(currentHero!=null)currentHero.Height=window.ActualHeight<730?128:171;
 }
 void Overview(){
  var hero=Add(content,new Grid{Height=171,Background=B("#201F21"),Margin=new Thickness(0,0,0,16)});
  hero.SizeChanged+=(o,e)=>{hero.Clip=new RectangleGeometry(new Rect(0,0,hero.ActualWidth,hero.ActualHeight),14,14);};
  hero.Loaded+=(o,e)=>hero.Height=window.ActualHeight<730?128:171;
  currentHero=hero;
  var skyline=Add(hero,new Skyline{IsHitTestVisible=false});
  RenderOptions.SetEdgeMode(skyline,EdgeMode.Aliased);
  var summary=Add(hero,new StackPanel{Margin=new Thickness(24,0,0,0),VerticalAlignment=VerticalAlignment.Center,Width=333,HorizontalAlignment=HorizontalAlignment.Left});
  link=Text(summary,"",29,White,true);
  connectionDetail=Text(summary,"",14,"#D6CDCA");connectionDetail.Margin=new Thickness(0,2,0,14);
  connectionDetail.TextWrapping=TextWrapping.NoWrap;connectionDetail.TextTrimming=TextTrimming.CharacterEllipsis;
  toggle=Btn(Line(summary),"Connect",()=>{
   if(!ready){Install();return;}
   if(S(state,"state")=="connected")Send(new Map{{"action","disconnect"}});else ConnectSelected(false);
  },true);
  toggle.MinWidth=132;
  var first=Box(content);
  setupCard=(Border)first.Parent;
  SetupStep(first,"01","Prepare your profiles","You can create and edit routes before setting up the helper.");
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
  relay=Endpoint(a,"01","Obscura relay",out relayCode,out relayId);
  exit=Endpoint(b,"02","Mullvad exit",out exitCode,out exitId);
  Gap(top,16);Add(top,new Border{Height=1,Background=B("#383739")});Gap(top,14);
  var metrics=Columns(top,3);transport=Metric(metrics,"\uE72E","Transport");latency=Metric(metrics,"\uE9D9","Tunnel latency");verdict=Metric(metrics,"\uE73E","Route check");
  Gap(top,14);
  var quality=Columns(top,3);baseline=Metric(quality,"\uE81C","Baseline");limit=Metric(quality,"\uE7BA","Warns above");health=Metric(quality,"\uE95E","Connection health");
  healthReason=Text(top,"",13,Muted);healthReason.Margin=new Thickness(0,12,0,0);
  var connect=Box(content);
  Text(connect,"Connection profile",17,White,true);Gap(connect,12);
  var bar=Add(connect,new DockPanel());
  var buttons=Line(bar);DockPanel.SetDock(buttons,Dock.Right);
  switchRoute=Btn(buttons,"Switch route",()=>ConnectSelected(false));
  Btn(buttons,"Edit profiles",()=>Open(1)).Margin=new Thickness(0);
  selected=Choice(bar,new[]{"International · keep relay filter"}.Concat(Names()));selected.MinWidth=180;
  Gap(connect,16);
  var flags=Columns(connect,3);
  strictStatus=Flag(flags,"\uEA18","Strict mode");
  splitStatus=Flag(flags,"\uE8AB","Separation");
  networkStatus=Flag(flags,"\uE701","Network");
  WarningCard();
  var actions=Find<StackPanel>("PageActions");
  dns=Btn(actions,"Check exit & DNS",()=>Send(new Map{{"action","privacy"}}));
  Btn(actions,"Compare routes",()=>Open(3)).Margin=new Thickness(0);
  UpdateOverview();
 }
 // One limit for the app and every key: baseline + percent + extra ms. The monitor reads it on its next pass.
 static int Limit(string name,int low,int high,int fallback){int n;return int.TryParse(Value(name),out n) && n>=low && n<=high?n:fallback;}
 void WarningCard(){
  var box=Box(content);
  Text(box,"Slow connection warning",17,White,true);
  Hint(box,"SLOW appears when the median of the last five probes passes this limit. LOSS appears when three of the last five fail. Stream Deck keys use the same limit.");
  var row=Add(box,new DockPanel());
  var save=Btn(Line(row),"Save limit",SaveLimit);save.VerticalAlignment=VerticalAlignment.Bottom;save.Margin=new Thickness(0);
  DockPanel.SetDock((UIElement)save.Parent,Dock.Right);
  var fields=Columns(row,2);
  slowPercent=Input(Add(fields,new StackPanel()),"Above baseline, %",Limit("SlowPercent",0,300,50).ToString());
  slowExtra=Input(Add(fields,new StackPanel()),"Plus, ms",Limit("SlowExtraMs",5,500,20).ToString());
  slowPercent.MaxLength=slowExtra.MaxLength=3;
  limitExample=Text(box,"",13,Muted);limitExample.Margin=new Thickness(0,10,0,0);
  slowPercent.TextChanged+=(o,e)=>ShowLimit();slowExtra.TextChanged+=(o,e)=>ShowLimit();
 }
 bool ReadLimit(out int percent,out int extra){
  extra=0;
  return int.TryParse(slowPercent.Text.Trim(),out percent) && int.TryParse(slowExtra.Text.Trim(),out extra) && percent>=0 && percent<=300 && extra>=5 && extra<=500;
 }
 void ShowLimit(){
  int percent,extra;
  if(!ReadLimit(out percent,out extra)){limitExample.Text="Use 0 to 300 % and 5 to 500 ms.";limitExample.Foreground=B(Amber);return;}
  bool live=Val(state,"baseline")!=null;long from=live?Num(state,"baseline"):30;
  limitExample.Text=(live?"With your current ":"For example, with a ")+from+" ms baseline, SLOW appears above "+Math.Round(from*(1+percent/100.0)+extra)+" ms.";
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
  baseline.Text=on?Ms(state,"baseline"):"—";
  limit.Text=on?Ms(state,"limit"):"—";
  health.Text=!known?"—":warned?(loss?"LOSS":"SLOW"):Yes(state,"ready")?"Healthy":"Learning";
  health.Foreground=B(warned?Amber:health.Text=="Healthy"?Good:Muted);
  string last=S(state,"probeWindow");
  healthReason.Text=!known?"Connect to measure a baseline."
   :warned && loss?S(state,"failedProbes")+" of the last "+last+" probes failed. Successful probes can still look fast."
   :warned?"The median of the last "+last+" probes is "+Ms(state,"recent")+", above the "+Ms(state,"limit")+" limit."
   :!Yes(state,"ready")?"Warnings start after 8 probes. "+samples+" so far, one every 20 seconds."
   :Val(state,"baseline")==null?"The first probes failed, so there is no baseline. Only LOSS warnings are active."
   :"The median of the last "+last+" probes is "+Ms(state,"recent")+". "+S(state,"failedProbes")+" failed.";
  healthReason.Foreground=B(warned?Amber:Muted);
  ShowLimit();
 }
 void UpdateOverview(){
  string phase=S(state,"state");
  bool on=phase=="connected";
  bool installingNow=!ready && !preview;
  setupCard.Visibility=installingNow?Visibility.Visible:Visibility.Collapsed;
  routeCard.Visibility=installingNow?Visibility.Collapsed:Visibility.Visible;
  link.Text=installingNow?"Set up Hopscura":on?"Connected":state.Count==0?"Checking connection":Yes(state,"missing")?"Obscura not found":phase=="disconnected"?"Disconnected":phase=="disconnecting"?"Disconnecting…":phase=="connecting"?"Connecting…":"Status unavailable";
  connectionDetail.Text=installingNow?"Enable live status and silent VPN controls.":on?"Via "+S(state,"relayCity",S(state,"relay"))+" to "+S(state,"city"):phase=="disconnected"?"Choose a profile below to set your route.":Yes(state,"missing")?"Install Obscura VPN and sign in first.":S(state,"text")!=""?S(state,"text"):"Waiting for the background monitor…";
  relay.Text=on?S(state,"relayCity",S(state,"relay")):phase=="disconnected"?"No relay":"Unavailable";
  exit.Text=on?S(state,"city"):phase=="disconnected"?"No exit":"Unavailable";
  relay.ToolTip=relay.Text;exit.ToolTip=exit.Text;
  relayCode.Text=on?S(state,"relayCountry","—"):"—";exitCode.Text=on?S(state,"country","—"):"—";
  relayId.Text=S(state,"relay","First hop");exitId.Text=S(state,"server","Second hop");
  transport.Text=S(state,"transport","—").ToUpperInvariant();
  latency.Text=Val(state,"ms")==null?"—":S(state,"ms")+" ms";
  verdict.Text=S(state,"route","—");verdict.Foreground=B(verdict.Text=="Match"?Good:verdict.Text=="—"?Muted:Amber);
  UpdateHealth(on);
  strictStatus.Text=Yes(policy,"strict")?"On":"Off";
  splitStatus.Text=Yes(policy,"split")?"On":"Off";
  networkStatus.Text=S(state,"networkProfile")==""?"Manual":S(state,"networkProfile");
  networkStatus.MaxWidth=95;networkStatus.TextWrapping=TextWrapping.NoWrap;networkStatus.TextTrimming=TextTrimming.CharacterEllipsis;networkStatus.ToolTip=networkStatus.Text;
  toggle.Content=installingNow?(installing?"Setting up…":"Set up helper"):on?"Disconnect":"Connect";
  toggle.IsEnabled=!busy && !installing && (installingNow || phase=="disconnected" || on);
  switchRoute.Visibility=installingNow?Visibility.Collapsed:Visibility.Visible;
  switchRoute.IsEnabled=on && !busy && !installingNow;dns.IsEnabled=switchRoute.IsEnabled;
  dns.Visibility=installingNow?Visibility.Collapsed:Visibility.Visible;
 }
 void ConnectSelected(bool compare){
  var req=new Map{{"action","connect"},{"where","International"},{"privacyMode",true}};
  if(selected.SelectedIndex>0)req["profile"]=selected.SelectedItem.ToString();
  if(compare)req["method"]="compare";
  Send(req);
 }

 static string Codes(string raw){
  var parts=Regex.Split(raw.Trim().ToUpperInvariant(),@"[\s,;]+").Where(v=>v!="").Select(v=>v=="UK"?"GB":v).Distinct().ToArray();
  if(parts.Any(c=>!Regex.IsMatch(c,"^[A-Z]{2}$")))throw new Exception("Use two-letter country codes, for example NL, BE.");
  return string.Join(",",parts);
 }
 void EditProfile(string name){
  content.Children.Clear();Find<StackPanel>("PageActions").Children.Clear();
  var p=Profile(name);var r=Val(p,"relay") as Map;
  var row=Add(content,new DockPanel());var right=Line(row);DockPanel.SetDock(right,Dock.Right);
  Btn(right,"New profile",()=>EditProfile(""));
  var names=Choice(row,new[]{"Create a profile"}.Concat(Names()),0);
  if(name!="")names.SelectedItem=name;
  names.SelectionChanged+=(o,e)=>{if(names.SelectedIndex>=0)EditProfile(names.SelectedIndex==0?"":names.SelectedItem.ToString());};
  Gap(content);var box=Box(content);
  var pair=Columns(box,2);var a=Add(pair,new StackPanel());var b=Add(pair,new StackPanel());
  var title=Input(a,"Profile name",name);
  Label(b,"Route");
  var mode=Choice(b,new[]{"Both outside my country","Exclude countries on both","International exit","Local exit","Choose exit countries"},Math.Max(0,Array.IndexOf(Modes,S(p,"where"))));
  var shared=Add(box,new StackPanel());
  var avoid=Input(shared,"Exclude from both hops",S(p,"exclude"));
  var guidance=Text(shared,"",13,Muted);guidance.Margin=new Thickness(0,6,0,5);
  var individual=Add(box,new StackPanel());
  var countries=Input(individual,"Exit countries",S(p,"countries"));
  var excluded=Input(individual,"Excluded exit countries",S(p,"exclude"));
  var cols=Columns(individual,2);
  var only=Input(Add(cols,new StackPanel()),"Allowed relay countries",S(r,"only"));
  var deny=Input(Add(cols,new StackPanel()),"Blocked relay countries",S(r,"exclude"));
  Action adjust=()=>{
   bool both=mode.SelectedIndex<2;
   shared.Visibility=both?Visibility.Visible:Visibility.Collapsed;
   individual.Visibility=both?Visibility.Collapsed:Visibility.Visible;
   countries.IsEnabled=mode.SelectedIndex==4;
   guidance.Text=mode.SelectedIndex==0?"Windows region is excluded automatically. Extra exclusions are optional.":"Enter countries to skip, for example GB, US.";
  };
  mode.SelectionChanged+=(o,e)=>adjust();adjust();
  Hint(box,"Use two-letter codes separated by commas. Applying a profile replaces the persistent relay filter.");

  var options=Box(content);
  Text(options,"Route preferences",17,White,true);Gap(options,5);
  var split=Check(options,"Require the relay and exit to be in different countries",Yes(p,"separate"));
  var strict=Check(options,"Disconnect if the relay violates the filter or the exit changes country",Yes(p,"strict"));
  Hint(options,"Requires an active monitor. Disconnecting can expose traffic outside the VPN.");
  var privacy=Check(options,"Privacy Mode · skip direct server pings",name=="" || Yes(p,"privacy"));
  var test=Check(options,"Test the five shortlisted exits before connecting",Yes(p,"test"));
  var actions=Find<StackPanel>("PageActions");
  Func<string> save=()=>{
   string n=title.Text.Trim();
   if(!Regex.IsMatch(n,@"^[a-zA-Z0-9_-]{1,32}$"))throw new Exception("Use 1–32 letters, digits, hyphens or underscores for the profile name.");
   int i=mode.SelectedIndex;
   var include=i==4?Codes(countries.Text):"";
   var skip=Codes(i<2?avoid.Text:excluded.Text);
   var allow=i<2?"":Codes(only.Text);
   var block=i<2?skip:Codes(deny.Text);
   if((i==4 && include=="") || (i==1 && skip==""))throw new Exception("Choose at least one country.");
   if(allow.Split(',').Intersect(block.Split(',')).Any(x=>x!=""))throw new Exception("A relay country cannot be both allowed and blocked.");
   if(!n.Equals(name,StringComparison.OrdinalIgnoreCase) && Names().Contains(n,StringComparer.OrdinalIgnoreCase) && !Ask("Replace profile "+n+"?"))return null;
   var data=new Map{{"where",Modes[i]},{"countries",include},{"exclude",skip},{"relay",new Map{{"only",allow},{"exclude",block}}},
    {"privacy",privacy.IsChecked==true},{"test",test.IsChecked==true},{"strict",strict.IsChecked==true},{"separate",split.IsChecked==true}};
   Registry.SetValue(@"HKEY_CURRENT_USER\"+Profiles,n,Json.Serialize(data));
   Note("Saved "+n);EditProfile(n);return n;
  };
  Btn(actions,"Save profile",()=>save(),true);
  Btn(actions,"Save & connect",()=>{var n=save();if(n!=null)Send(new Map{{"action","connect"},{"profile",n}});});
  if(name!="")Btn(actions,"Delete",()=>{
   if(!Ask("Delete "+name+" and its network bindings?"))return;
   var bindings=Rows(Value("Networks"));bindings.RemoveAll(x=>S(x,"profile").Equals(name,StringComparison.OrdinalIgnoreCase));Save("Networks",bindings);
   using(var key=Registry.CurrentUser.OpenSubKey(Profiles,true)){key.DeleteValue(name);}
   EditProfile("");Note("Deleted "+name);
  });
 }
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
  Hint(box,"On joining a matching network, the background monitor applies the saved profile automatically. A network name alone cannot prove a network is trusted.");
  Gap(box);
  var row=Add(box,new DockPanel());
  var right=Line(row);DockPanel.SetDock(right,Dock.Right);
  var select=Choice(row,Names());
  var bind=Btn(right,"Link profile",()=>{
   var network=S(state,"network");if(network=="" || select.SelectedIndex<0)throw new Exception("Wait for a network and choose a saved profile.");
   var n=select.SelectedItem.ToString();
   if(!Ask("Apply "+n+" now and automatically on joining "+network+"? This can reconnect the VPN."))return;
   var list=Rows(Value("Networks"));list.RemoveAll(x=>S(x,"network")==network);
   list.Add(new Map{{"network",network},{"profile",n}});Save("Networks",list);Open(2);
  },true);
  if(select.Items.Count==0){bind.IsEnabled=false;select.Items.Add("No profiles saved");select.SelectedIndex=0;select.IsEnabled=false;Btn(Line(box),"Create profile",()=>Open(1)).Margin=new Thickness(0,12,0,0);}
  var bindings=Rows(Value("Networks"));
  if(bindings.Count==0)Empty(content,"\uE701","No linked networks","Choose a profile above to apply it when this network connects.");
  foreach(var item in bindings){
   var line=Box(content);var d=Add(line,new DockPanel());var end=Line(d);DockPanel.SetDock(end,Dock.Right);
   Btn(end,"Forget",()=>{bindings.Remove(item);Save("Networks",bindings);Open(2);});
   Text(d,S(item,"network")+"    →    "+S(item,"profile"),16,White,true);
  }
 }
 void Benchmarks(){
  var b=Box(content);
  Text(b,"Compare three routes",19,White,true);
  Hint(b,"Each visit measures five TCP connections through the tunnel. The VPN reconnects between exits, then connects to the best measured exit. Obscura chooses the relay each time.");
  Gap(b);
  var d=Add(b,new DockPanel());var right=Line(d);DockPanel.SetDock(right,Dock.Right);
  Btn(right,"Run benchmark",()=>{if(Ask("This test interrupts your connection and changes the active exit. Continue?"))ConnectSelected(true);},true);
  selected=Choice(d,new[]{"International · keep relay filter"}.Concat(Names()));
  var rows=Rows(Value("Benchmarks"));
  Text(content,"Recent measurements",17,White,true);Gap(content);
  if(rows.Count==0){Empty(content,"\uE9D9","No benchmarks yet","Run a comparison to see latency, jitter and failed probes for each route.");return;}
  var table=Box(content);
  Header(table,new[]{"Visit","Relay → exit","Median","Jitter","Failed"});
  foreach(var x in rows.Take(30)){
   Header(table,new[]{DateTimeOffset.FromUnixTimeMilliseconds(Num(x,"time")).LocalDateTime.ToString("dd MMM HH:mm"),S(x,"relay")+" → "+S(x,"exit"),Ms(x,"ms"),Ms(x,"jitter"),S(x,"failed")+"/"+S(x,"attempts")},false);
  }

 }
 static string Ms(Map m,string k){return Val(m,k)==null?"—":S(m,k)+" ms";}
 static void Header(Panel p,string[] cells,bool heading=true){
  var g=Add(p,new Grid{Margin=new Thickness(0,7,0,7)});
  for(int i=0;i<cells.Length;i++){
   g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(i==1?2.6:i==0?1.45:1,GridUnitType.Star)});
   var t=Text(g,cells[i],heading?12:13,heading?Muted:i==2?Accent:White,heading);
   t.Margin=new Thickness(0,0,5,0);Grid.SetColumn(t,i);
  }
  Add(p,new Border{Height=1,Background=B("#333335")});
 }
 void History(){
  historyTime=Num(state,"sampleAt");
  var data=Rows(Value("RouteSamples"));
#if PREVIEW
  if(preview) {
   data=Enumerable.Range(0,60).Select(i=>new Map{{"ms",i==14?null:(object)(30+(int)(6*Math.Cos(i*.4))+(i%5)+(i%17==0?17:0))},
     {"time",Now-i*20000},{"entry",i<34?"BE":"DE"},{"country","NL"},{"relay",i<34?"BRU-001":"FRA-002"},{"exit","nl-ams-wg-006"}}).ToList();
  }
#endif
  if(data.Count==0){
   Empty(content,"\uE81C","No route history yet","Keep Stream Deck or the app open while connected. The monitor samples your route every 20 seconds.");
   Btn(Line(content),"Back to overview",()=>Open(0));return;
  }
  var box=Box(content);
  Text(box,"Tunnel latency",18,White,true);
  Gap(box,15);
  var points=data.Take(60).Where(x=>Val(x,"ms")!=null).Select(x=>Num(x,"ms")).ToArray();
  var metrics=Columns(box,3);
  Metric(metrics,"\uE9D9","Mean").Text=points.Length==0?"—":Math.Round(points.Average())+" ms";
  Metric(metrics,"\uE74A","Lowest").Text=points.Length==0?"—":points.Min()+" ms";
  Metric(metrics,"\uE74B","Highest").Text=points.Length==0?"—":points.Max()+" ms";Gap(box,10);
  Hint(box,"Latest 60 samples, collected every 20 seconds. Amber marks a failed TCP probe.");
  var chart=Columns(box,60);chart.Height=92;chart.Margin=new Thickness(0,14,0,8);
  double max=Math.Max(50,data.Take(60).Select(x=>Num(x,"ms")).DefaultIfEmpty().Max());
  foreach(var x in data.Take(60).Reverse()){
   long ms=Num(x,"ms");
   Add(chart,new Border{VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(1,0,1,0),Background=B(ms>0?Accent:Amber),
    CornerRadius=new CornerRadius(2),Height=ms>0?Math.Max(4,90*ms/max):6,ToolTip=S(x,"relay")+" → "+S(x,"exit")+" · "+Ms(x,"ms")});
  }

  var axis=Add(box,new DockPanel());
  var latest=Mono(axis,"Latest",Muted,12);DockPanel.SetDock(latest,Dock.Right);
  Mono(axis,DateTimeOffset.FromUnixTimeMilliseconds(Num(data[Math.Min(data.Count,60)-1],"time")).LocalDateTime.ToString("g"),Muted,12);
  var table=Box(content);
  Text(table,"Route reliability",18,White,true);Hint(table,"Up to 720 samples on this PC. Failures count unsuccessful tunnel probes.");Gap(table);
  Header(table,new[]{"Countries","Relay → exit","Mean","Samples","Failed"});
  foreach(var group in data.GroupBy(x=>S(x,"relay")+" → "+S(x,"exit"))){
   var x=group.First();var ok=group.Where(z=>Val(z,"ms")!=null).ToList();
   Header(table,new[]{S(x,"entry")+" → "+S(x,"country"),group.Key,ok.Count>0?Math.Round(ok.Average(z=>Num(z,"ms")))+" ms":"—",group.Count().ToString(),(group.Count()-ok.Count).ToString()},false);
  }
  Btn(Line(content),"Clear route data",()=>{if(Ask("Clear all route samples and benchmark results?")){Save("RouteSamples",new object[0]);Save("Benchmarks",new object[0]);Open(4);}});
 }
 void Firewall(){
  var b=Box(content);
  Text(b,"Obscura outbound rule",18,White,true);
  Hint(b,"This rule applies to the Obscura service across the PC. Changes persist after disconnecting. Refresh updates blocked IPv4 addresses from the current relay catalog.");
  Gap(b);
  var limits=Columns(b,2);
  Metric(limits,"\uE73E","Allowed countries").Text=S(policy,"only")==""?"Any":S(policy,"only");
  Metric(limits,"\uE711","Excluded countries").Text=S(policy,"exclude")==""?"None":S(policy,"exclude");
  Gap(b);
  var actions=Line(b);
  foreach(string m in new[]{"inspect","refresh","reset"}){
   Btn(actions,m=="inspect"?"Inspect rule":m=="refresh"?"Refresh addresses":"Restore defaults",()=>{
    if(m=="reset" && !Ask("Clear the Hopscura rule, country separation and strict mode?"))return;
    Send(new Map{{"action","firewall"},{"mode",m}});
   },m=="inspect");
  }
  var report=Parse(Value("FirewallReport"));
  if(report.Count==0){Empty(content,"\uEA18","No inspection yet","Inspect the rule to see blocked relays and missing addresses.");return;}
  var table=Box(content);
  Text(table,Yes(report,"enabled")?"Block rule enabled":"No enabled block rule",16,White,true);
  if(Num(report,"time")>0)Hint(table,"Checked "+DateTimeOffset.FromUnixTimeMilliseconds(Num(report,"time")).LocalDateTime.ToString("g"));
  var ips=Val(report,"addresses") as object[]??new object[0];
  var list=Rows(Json.Serialize(Val(report,"blocked")));
  Header(table,new[]{"Relay","Address","City","Country","In rule"});
  foreach(var x in list)Header(table,new[]{S(x,"id"),S(x,"ip"),S(x,"city"),S(x,"country").ToUpperInvariant(),Yes(x,"listed")?"Yes":"Missing"},false);
  foreach(var ip in ips.Where(ip=>!list.Any(x=>S(x,"ip")==ip.ToString())))Hint(table,"Stale address   "+ip);
 }

 void Restore(){
  window.Show();window.WindowState=WindowState.Normal;window.Activate();tray.Visible=false;
 }
 [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
 static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
 void Build(){
  using(var xaml=Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))window=(Window)XamlReader.Load(xaml);
  window.SizeChanged+=ResizeHero;
  window.SourceInitialized+=(o,e)=>{
   var handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;
   int dark=1;
   if(DwmSetWindowAttribute(handle,20,ref dark,sizeof(int))!=0)DwmSetWindowAttribute(handle,19,ref dark,sizeof(int));
  };
  content=Find<StackPanel>("ContentArea");notice=Find<TextBlock>("Notice");setup=Find<Button>("Setup");cancel=Find<Button>("Cancel");
  using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("brand.png")){
   var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();
   Find<Image>("Brand").Source=bitmap;
  }
  var nav=Find<StackPanel>("Nav");
  for(int i=0;i<Pages.Length;i++){
   int target=i;
   if(i==0 || i==3){
    if(i>0)Gap(nav,18);
    Mono(nav,i==0?"CONNECTION":"DIAGNOSTICS","#A29C9C",12).Margin=new Thickness(13,0,0,10);
   }
   var btn=Btn(nav,"",()=>Open(target));tabs.Add(btn);
   btn.HorizontalContentAlignment=HorizontalAlignment.Left;btn.Padding=new Thickness(13,12,10,12);btn.Margin=new Thickness(0,0,0,6);
   var line=new StackPanel{Orientation=Orientation.Horizontal};
   var icon=Text(line,Icons[i],16,Muted);icon.FontFamily=new FontFamily("Segoe MDL2 Assets");icon.Margin=new Thickness(0,0,12,0);
   icon.SetBinding(TextBlock.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){Source=btn});
   var caption=Text(line,Pages[i],14,White,true);caption.SetBinding(TextBlock.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){Source=btn});
   btn.Content=line;
  }
  setup.Click+=(o,e)=>Safe(Install);
  Find<Button>("Update").Click+=(o,e)=>Safe(()=>Process.Start("https://github.com/"+Releases).Dispose());
  var updates=Find<CheckBox>("UpdateCheck");updates.IsChecked=Value("CheckUpdates")!="0";
  updates.Click+=(o,e)=>Safe(()=>{
   bool on=updates.IsChecked==true;Save("CheckUpdates",on?1:0);lastUpdateCheck=0;
   if(!on)Find<Button>("Update").Visibility=Visibility.Collapsed;
   Note(on?"Hopscura will check GitHub for updates once a day.":"Update checks are off for the app and Stream Deck.");
  });
  cancel.Click+=(o,e)=>Safe(()=>{File.WriteAllText(F("cancel"),"");Note("Cancellation requested. Waiting for the current step…");});
 }
 void Run(){
  new Application();MoveOldData();Directory.CreateDirectory(dir);Build();
  ready=Current();
  tray=new Forms.NotifyIcon{Text="Hopscura",Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location)};
  tray.DoubleClick+=(o,e)=>Restore();
  var menu=new Forms.ContextMenuStrip();
  menu.Items.Add("Show Hopscura",null,(o,e)=>Restore());
  menu.Items.Add("Exit",null,(o,e)=>window.Close());tray.ContextMenuStrip=menu;
  Find<Button>("Tray").Click+=(o,e)=>{tray.Visible=true;window.Hide();};
  var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
  timer.Tick+=(o,e)=>Safe(Tick);
  window.Closed+=(o,e)=>{timer.Stop();tray.Dispose();};
  Open(0);Safe(Tick);timer.Start();Application.Current.Run(window);
 }
#if PREVIEW
 void Render(){
  preview=true;new Application();Build();
  state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":31,\"health\":\"ok\",\"ready\":true,\"baseline\":30,\"recent\":31,\"limit\":65,\"failedProbes\":0,\"probeWindow\":5,\"samples\":12}");
  notice.Text="Monitor active    /    connected";
  for(int i=0;i<Pages.Length+1;i++){
   if(i==Pages.Length){state.Clear();preview=false;notice.Text="Setup pending   ·   Profiles are available offline.";}
   Open(i%Pages.Length);
   var root=Find<Grid>("Root");
   foreach(int w in new int[]{1070,900}){
    int h=w==1070?720:615;
    if(currentHero!=null)currentHero.Height=w==1070?171:128;
    root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
    var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
    image.Render(root);
    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
    using(var stream=File.Create(Path.Combine("backup","preview-"+i+(w==900?"-small":"")+".png")))png.Save(stream);
   }
  }
  // The two warnings, tall enough to show the limit card.
  preview=true;
  foreach(var reason in new[]{"loss","latency"}){
   state=Parse("{\"state\":\"connected\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":36,\"health\":\"slow\",\"reason\":\""+reason+"\",\"ready\":true,\"baseline\":30,\"recent\":"+(reason=="loss"?"36":"82")+",\"limit\":65,\"failedProbes\":"+(reason=="loss"?"3":"0")+",\"probeWindow\":5,\"samples\":12}");
   Open(0);
   var page=Find<Grid>("Root");page.Measure(new Size(1070,1120));page.Arrange(new Rect(0,0,1070,1120));page.UpdateLayout();
   var shot=new RenderTargetBitmap(1070,1120,96,96,PixelFormats.Pbgra32);shot.Render(page);
   var file=new PngBitmapEncoder();file.Frames.Add(BitmapFrame.Create(shot));
   using(var stream=File.Create(Path.Combine("backup","preview-"+reason+".png")))file.Save(stream);
  }
 }
#endif
 [STAThread] static void Main(){
#if PREVIEW
  new Desktop().Render();
#else
  try{new Desktop().Run();}catch(Exception e){MessageBox.Show(e.Message,"Hopscura");}
#endif
 }
}
