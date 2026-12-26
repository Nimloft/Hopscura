// Presses everything in a copy of the app: dotnet run --project src/Tools -- ui. The system, the internet, dialogs and the settings are replaced by Fake.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Avalonia.VisualTree;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

sealed class FakeKey:IDisposable {
 public static Dictionary<string,object> All=new Dictionary<string,object>(StringComparer.OrdinalIgnoreCase);
 readonly string path;public FakeKey(string p){path=p;}
 public object GetValue(string n){return GetValue(n,null);}
 public object GetValue(string n,object other){object v;return All.TryGetValue(path+"|"+n,out v)?v:other;}
 public object GetValue(string n,object other,RegistryValueOptions o){return GetValue(n,other);}
 public RegistryValueKind GetValueKind(string n){return RegistryValueKind.String;}
 public void SetValue(string n,object v){All[path+"|"+n]=v is int?v:v.ToString();}
 public void SetValue(string n,object v,RegistryValueKind k){SetValue(n,v);}
 public void DeleteValue(string n,bool must){All.Remove(path+"|"+n);}
 public void DeleteValue(string n){if(!All.Remove(path+"|"+n))throw new ArgumentException("No value "+n);}
 public string[] GetValueNames(){return All.Keys.Where(k=>k.StartsWith(path+"|",StringComparison.OrdinalIgnoreCase)).Select(k=>k.Substring(path.Length+1)).ToArray();}
 public FakeKey OpenSubKey(string n){return OpenSubKey(n,false);}
 public FakeKey OpenSubKey(string n,bool write){var p=path+"\\"+n;return All.Keys.Any(k=>k.StartsWith(p,StringComparison.OrdinalIgnoreCase))?new FakeKey(p):null;}
 public string[] GetSubKeyNames(){return new string[0];}
 public FakeKey CreateSubKey(string n){return new FakeKey(path+"\\"+n);}
 public void DeleteSubKeyTree(string n,bool must){foreach(var k in All.Keys.Where(k=>k.StartsWith(path+"\\"+n,StringComparison.OrdinalIgnoreCase)).ToList())All.Remove(k);}
 public void Dispose(){}
}
static class Fake {
 public static void AtSignIn(bool on,string exe){Did("start at sign-in "+on);}
 public static string Folder=Environment.GetEnvironmentVariable("HOPSCURA_TEST");
 public static List<string> Log=new List<string>(),Bugs=new List<string>();
 public static int Answer=-1;
 public static FakeKey CurrentUser=new FakeKey("HKEY_CURRENT_USER"),LocalMachine=new FakeKey("HKEY_LOCAL_MACHINE");
 public static object GetValue(string key,string name,object other){return new FakeKey(key).GetValue(name,other);}
 public static void SetValue(string key,string name,object value){new FakeKey(key).SetValue(name,value);}
 public static void Did(string what){Log.Add(what);}
 // A message for people is thrown as a plain Exception. Any other kind is a mistake in the code.
 public static void Caught(Exception e){if(e.GetType()!=typeof(Exception) && !(e is WebException))Bugs.Add(e.GetType().Name+": "+e.Message+" "+(e.StackTrace??"").Split('\n')[0].Trim());}
 public static Process Start(string url){Did("open "+url);return null;}
 public static Process Start(ProcessStartInfo i){
  Did("start "+(i.Verb=="runas"?"as administrator ":"")+Path.GetFileName(i.FileName)+(i.FileName.EndsWith("schtasks.exe")?" "+i.Arguments:""));
  return Process.Start(OperatingSystem.IsWindows()?new ProcessStartInfo("cmd.exe","/c exit 0"){UseShellExecute=false,CreateNoWindow=true}:new ProcessStartInfo("/bin/true"){UseShellExecute=false});
 }
 public static Process[] None(string name){return new Process[0];}
 public static bool? File(object dialog){Did("file dialog "+dialog.GetType().Name);return false;}
 public static string Clipped="";
 public static void Clip(string text){Clipped=text;Did("clipboard "+text.Length+" characters");}
 public static WebRequest Web(string url){throw new WebException("Offline");}
 public static WebClient Client(){throw new WebException("Offline");}
 public static IPAddress[] Lookup(string name){throw new WebException("Offline");}
 public static Action Asked;           // What happens while a question is open.
 public static int Choose(string message,string[] actions){if(Asked!=null)Asked();Did("ask "+message.Replace("\n"," ")+" ["+string.Join("|",actions)+"]");return Math.Min(Answer,actions.Length-1);}
}
partial class Desktop {
 const string Connected="{\"state\":\"connected\",\"exit\":\"mullvad-nl-ams-wg-006\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":31,\"health\":\"ok\",\"ready\":true,\"baseline\":30,\"recent\":31,\"limit\":65,\"failedProbes\":0,\"probeWindow\":5,\"samples\":12,\"port\":53,\"killSwitch\":\"off\",\"network\":\"Home\",\"relayHost\":\"DataPacket\",\"exitHost\":\"DataPacket\",\"exitOwned\":false,\"exitRam\":true,\"obscura\":{\"signedIn\":true,\"active\":true,\"until\":1999000000000,\"renews\":1999000000000,\"quantum\":true,\"padding\":false,\"tcp\":false,\"smallMtu\":false,\"autoConnect\":false,\"lan\":false,\"keyAt\":1797900000000},\"dnsBlock\":{\"ad\":true},\"dns\":{\"provider\":\"controld-p2\",\"name\":\"Control D Free\",\"encrypted\":true,\"servers\":\"76.76.2.22;76.76.10.22\",\"health\":\"ok\"}}";
 static readonly string[] Scenes={"connected","disconnected","blocked","setup","busy"};
 string scene;
 void Seed(){
  string hk="HKEY_CURRENT_USER\\"+HK,lm="HKEY_LOCAL_MACHINE\\"+HK;FakeKey.All.Clear();
  Action<string,string> put=(n,v)=>Fake.SetValue(hk,n,v);
  foreach(var n in new[]{"Travel","Work"})Fake.SetValue(hk+"\\Profiles",n,"{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"FR\",\"relay\":{\"only\":\"\",\"exclude\":\"FR\"},\"privacy\":true,\"test\":false}");
  put("Favourites","[{\"id\":\"mullvad-ie-dub-wg-101\",\"server\":\"ie-dub-wg-101\",\"city\":\"Dublin\",\"country\":\"IE\"}]");
  put("AppProfiles","[{\"app\":\"game.exe\",\"profile\":\"Travel\",\"auto\":true}]");put("Networks","[{\"network\":\"Office\",\"profile\":\"Work\"}]");
  put("Schedules","[{\"id\":\"a1\",\"time\":\"08:30\",\"days\":\"1111100\",\"kind\":\"connect\",\"profile\":\"Work\"}]");
  put("TrustedNetworks","[\"Home\"]");put("NetworkGuard","1");put("Welcomed","1");
  if(scene=="hosts")put("KillTip","\"0\"");
  put("ActiveProfile","{\"exit\":\"mullvad-nl-ams-wg-006\",\"profile\":\"Travel\",\"hosts\":\"\",\"owned\":false}");
  // The person chose to block the local network too, and has the kill switch off.
  Fake.SetValue(lm,"KillSwitch",scene=="blocked"?"{\"on\":true,\"lan\":false}":"{\"on\":false,\"lan\":false}");
  Fake.SetValue(@"HKEY_CURRENT_USER\Control Panel\International\Geo","Name","GB");
  Fake.SetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Obscura VPN Service","Start","2");
 }
 void Fresh(int p,int at){
  Fake.Log.Clear();Seed();Directory.CreateDirectory(dir);File.Delete(F("request.json"));File.Delete(F("cancel"));File.Delete(F("status.json"));
  File.WriteAllText(EventFile,"{\"k\":\"connected\",\"t\":"+Now+",\"why\":\"app\",\"city\":\"Oslo\"}\n");
  obscuraWaiting.Clear();requested=0;busy=scene=="busy";installing=waiting=expecting=cancelling=siteBusy=false;tasks=null;editor=null;step=p==WelcomePage?at:0;ready=scene!="setup";lastAction="connect";
  portHidden="";answered="";setup.IsEnabled=true;picked=false;activityKind=0;
  state=Parse(scene=="disconnected"?"{\"state\":\"disconnected\",\"killSwitch\":\"off\",\"network\":\"Home\"}":scene=="setup"?"{}":Connected);
  if(!Os.Win && S(state,"killSwitch")=="off")state["killSwitch"]="on";
  if(scene=="tips" || scene=="hosts")state.Remove("port");      // Its warning takes the place of the tips.
  if(scene=="blocked"){state["killSwitch"]="blocking";state["state"]="connecting";state["offer"]=new Map{{"id","1"},{"app","game.exe"},{"profile","Travel"},{"opened",true}};}
  // Profiles has forms: a new one, My settings and a saved one. The fourth is the one for maximum privacy. From 100 up, everything that is folded away is open.
  Open(p);if(p==1 && at%100>0){if(at%100==4)NewPrivate();else EditProfile(at%100==1?"":at%100==2?Mine:"Travel");}UpdatePage();Lay();
  if(at>=100){foreach(var x in Folded())((Action)x.Tag)();Lay();}
 }
 List<FrameworkElement> Folded(){return Under(content).Where(e=>e.Tag is Action).ToList();}
 bool asShown;void Lay(){if(asShown){window.UpdateLayout();return;}var r=Find<Grid>("Root");r.Measure(new Size(1070,2600));r.Arrange(new Rect(0,0,1070,2600));r.UpdateLayout();}
 static void Pump(){Dispatcher.UIThread.RunJobs();}
 static bool Shows(FrameworkElement e){for(DependencyObject x=e;x!=null;x=VisualTreeHelper.GetParent(x)){var u=x as UIElement;if(u!=null && u.Visibility!=Visibility.Visible)return false;}return true;}
 static string Words(FrameworkElement e){
  string name=AutomationProperties.GetName(e)??"";var c=e as ContentControl;
  if(name=="" && c!=null)name=c.Content as string??string.Join(" ",Under(c).OfType<TextBlock>().Select(t=>t.Text));return e.GetType().Name+" '"+name+"'";
 }
 // Everything a person could see or that was stored.
 string Look(){
  var t=new StringBuilder("page "+page+" step "+step+"\n");
  foreach(var e in Under(Find<Grid>("Root")).Where(Shows)){
   if(e is TextBlock)t.AppendLine(((TextBlock)e).Text);else if(e is TextBox)t.AppendLine("="+((TextBox)e).Text);
   else if(e is ToggleButton)t.AppendLine(((ToggleButton)e).IsChecked+"");else if(e is ComboBox)t.AppendLine(((ComboBox)e).SelectedIndex+" of "+((ComboBox)e).Items.Count);
   if(e is Button)t.AppendLine(e.IsEnabled+"");
  }
  foreach(var v in FakeKey.All.OrderBy(v=>v.Key))t.AppendLine(v.Key+"="+v.Value);
  if(!Directory.Exists(dir))t.AppendLine("no data");else foreach(var f in Directory.GetFiles(dir).OrderBy(f=>f))t.AppendLine(Path.GetFileName(f)+" "+new FileInfo(f).Length);
  return t.ToString();
 }
 List<Control> Targets(){return Under(Find<Grid>("Root")).OfType<Control>().Where(c=>(c is Button || c is CheckBox || c is RadioButton || c is ComboBox) && c.IsEnabled && Shows(c) && c.TemplatedParent==null).ToList();}
 // The lists the helper keeps, with a few places.
 void Catalog(){
  string to2=Path.Combine(dir,"catalog");Directory.CreateDirectory(to2);
  var all="be-bru Belgium Brussels 50.83 4.33|nl-ams Netherlands Amsterdam 52.35 4.92|ie-dub Ireland Dublin 53.35 -6.26|fr-par France Paris 48.86 2.35|de-fra Germany Frankfurt 50.11 8.68|gb-lon UK London 51.51 -0.09".Split('|').Select(x=>x.Split(' ')).ToList();
  Func<string,double> number=x=>double.Parse(x,System.Globalization.CultureInfo.InvariantCulture);
  File.WriteAllText(Path.Combine(to2,"mullvad.json"),Json.Serialize(new Map{{"locations",all.ToDictionary(x=>x[0],x=>(object)new Map{{"country",x[1]},{"city",x[2]},{"latitude",number(x[3])},{"longitude",number(x[4])}})}}));
  File.WriteAllText(Path.Combine(to2,"relays.json"),Json.Serialize(new[]{"BRU-001 be bru","PAR-002 fr par"}.Select(x=>x.Split(' ')).Select(x=>new Map{{"id",x[0]},{"country_code",x[1]},{"city_code",x[2]}}).ToArray()));
 }
 StreamWriter to;HashSet<string> requests=new HashSet<string>();
 void Report1(string where,string what,Action act,bool mayBeQuiet){
  foreach(int answer in new[]{-1,0,1}){
   Fake.Answer=answer;Fake.Bugs.Clear();act();
   string sent=File.Exists(F("request.json"))?File.ReadAllText(F("request.json")):"";if(sent!="")requests.Add(sent);
   bool changed=before!=after;
   foreach(var bug in Fake.Bugs)to.WriteLine("BUG\t"+scene+"\t"+where+"\t"+what+"\t"+bug);
   if(!changed && Fake.Log.Count==0 && !mayBeQuiet)to.WriteLine("DEAD\t"+scene+"\t"+where+"\t"+what);
   to.WriteLine("DID\t"+scene+"\t"+where+"\t"+what+"\t"+(answer<0?"":"answer "+answer+": ")+string.Join("; ",Fake.Log)+(sent==""?"":"  SENT "+sent)+(changed?"  NOTE "+notice.Text:""));
   if(!Fake.Log.Any(l=>l.StartsWith("ask ")))break;
   if(answer==0 && !Fake.Log.Any(l=>l.StartsWith("ask ") && l.Contains("|")))break;
  }
 }
 // What 1.7.0 added.
 void Added(Action<bool,string> want,Action<string> press,Func<string,Button> named,Action count){
  Func<string,Button> by=n=>Targets().OfType<Button>().FirstOrDefault(b=>(AutomationProperties.GetName(b)??"")==n);
  Action<string> hit=n=>{count();var b=by(n);if(b==null){want(false,"No button "+n+" on "+Pages[page]);return;}b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Lay();};
  Func<string,TextBox> box=n=>Under(content).OfType<TextBox>().First(t=>Shows(t) && (AutomationProperties.GetName(t)??"")==n);
  Func<string,ComboBox> pick=n=>Under(content).OfType<ComboBox>().First(t=>Shows(t) && (AutomationProperties.GetName(t)??"")==n);
  Func<string,bool> reads=n=>Under(content).OfType<TextBlock>().Any(t=>Shows(t) && t.Text==n);
  Func<string,string,string> each=(key,part)=>string.Join(" ",Rows(Value(key)).Select(r=>S(r,part)));
  // Which problem gets the notification.
  Func<string,Map> with=json=>Parse(json);
  foreach(var (json,down,dns,says) in new[]{("{\"state\":\"connected\"}",false,"",""),("{\"state\":\"connecting\",\"killSwitch\":\"off\"}",true,"","drop"),("{\"state\":\"connecting\",\"killSwitch\":\"off\"}",false,"",""),("{\"state\":\"connecting\",\"killSwitch\":\"blocking\"}",true,"","killswitch"),
   ("{\"state\":\"connecting\",\"killSwitch\":\"ready\",\"killError\":\"x\"}",true,"","killdrop"),("{\"state\":\"connected\",\"killSwitch\":\"ready\",\"killError\":\"x\"}",false,"","killerror"),("{\"state\":\"unknown\"}",true,"No answer","drop"),("{\"state\":\"connected\",\"reason\":\"loss\"}",false,"No answer","loss"),("{\"state\":\"connected\"}",false,"No answer","dns")})
   want(ProblemOf(with(json),down,dns)==says,"The notification for "+json+": "+ProblemOf(with(json),down,dns)+", not "+says);
  // A question about a program waits until the internet is back.
  if(scene=="blocked"){Fresh(0,0);want(Offer!=null && !Shows(offerCard) && Shows(killCard),"The question about a program is there while the internet is blocked");state["killSwitch"]="on";state["state"]="connected";UpdateOverview();Lay();want(Shows(offerCard)==!busy,"The question does not come back");}
  // Programs: an edited rule keeps its place and stays paused. Cancel leaves nothing behind for the next one.
  string rules="[{\"app\":\"a.exe\",\"profile\":\"Work\",\"auto\":true},{\"app\":\"b.exe\",\"profile\":\"Work\",\"auto\":false},{\"app\":\"c.exe\",\"profile\":\"Travel\",\"auto\":true}]";
  if(Os.Win){
   Action begin=()=>{Fresh(AutoPage,0);Save("AppProfiles",Json.Deserialize<object>(rules));Open(AutoPage);Lay();};
   begin();hit("Pause b.exe");want(reads("Paused") && by("Resume b.exe")!=null && !Yes(AppRules(Value("AppProfiles"))[1],"on"),"A program cannot be paused");
   hit("Edit b.exe");want(box("Program file name").Text=="b.exe" && pick("Profile for this program").SelectedItem as string=="Work" && named("Save changes")!=null,"Edit does not fill in the program");
   box("Program file name").Text="z.exe";pick("Profile for this program").SelectedItem="Travel";press("Save changes");
   want(each("AppProfiles","app")=="a.exe z.exe c.exe" && each("AppProfiles","profile")=="Work Travel Travel" && !Yes(AppRules(Value("AppProfiles"))[1],"on"),"The programs after an edit: "+Value("AppProfiles"));
   hit("Resume z.exe");want(Yes(AppRules(Value("AppProfiles"))[1],"on"),"A program cannot be resumed");
   hit("Edit z.exe");box("Program file name").Text="c.exe";press("Save changes");want(each("AppProfiles","app")=="a.exe c.exe","Editing one into another keeps both: "+each("AppProfiles","app"));
   begin();hit("Edit a.exe");press("Cancel");press("Add program");want(box("Program file name").Text=="" && named("Save program")!=null,"Cancel leaves the program in the form");box("Program file name").Text="d.exe";press("Save program");want(each("AppProfiles","app")=="a.exe b.exe c.exe d.exe","Adding after Cancel: "+each("AppProfiles","app"));
   begin();hit("Move c.exe up");want(each("AppProfiles","app")=="a.exe c.exe b.exe","Moving one up: "+each("AppProfiles","app"));
  }
  // Schedules: the same, and it keeps its ID, so one that ran today does not run again.
  {Action begin=()=>{Fresh(AutoPage,0);Save("Schedules",Json.Deserialize<object>("[{\"id\":\"a1\",\"time\":\"09:00\",\"days\":\"1100000\",\"kind\":\"connect\",\"profile\":\"Work\",\"on\":false},{\"id\":\"a2\",\"time\":\"10:00\",\"days\":\"0000011\",\"kind\":\"dns\",\"provider\":\"quad9\",\"on\":true}]"));Open(AutoPage);Lay();};
   begin();hit("Edit 09:00");want(box("Time").Text=="09:00" && pick("Scheduled profile").SelectedItem as string=="Work","Edit does not fill in the schedule");box("Time").Text="11:15";press("Save changes");
   var now=SchedulesIn(Value("Schedules"));want(now.Count==2 && S(now[0],"id")=="a1" && S(now[0],"time")=="11:15" && S(now[0],"days")=="1100000" && S(now[0],"profile")=="Work" && !Yes(now[0],"on"),"The schedule after an edit: "+Value("Schedules"));
   hit("Edit 10:00");press("Save changes");now=SchedulesIn(Value("Schedules"));want(S(now[1],"provider")=="quad9" && S(now[1],"kind")=="dns" && S(now[1],"days")=="0000011" && Yes(now[1],"on"),"Saving a DNS schedule without a change: "+Value("Schedules"));
   begin();hit("Edit 10:00");press("Cancel");press("Add to schedule");want(box("Time").Text=="08:30" && pick("Scheduled profile").SelectedIndex==0 && named("Save schedule")!=null,"Cancel leaves the schedule in the form");}
  // Networks: one line each, whether linked, trusted or both. Undo brings back both.
  Fresh(2,0);Save("Networks",Json.Deserialize<object>("[{\"network\":\"Office\",\"profile\":\"Work\"},{\"network\":\"Hotel\",\"profile\":\"Travel\"}]"));Save("TrustedNetworks",new[]{"Office","Mum"});Open(2);Lay();
  want(string.Join("|",Targets().OfType<Button>().Where(b=>b.Content as string=="Remove").Select(b=>AutomationProperties.GetName(b)))=="Remove Office|Remove Hotel|Remove Mum","The list of networks");
  string links=Value("Networks"),safe=Value("TrustedNetworks");hit("Remove Office");want(each("Networks","network")=="Hotel" && string.Join(" ",Trusted())=="Mum","Removing a network leaves part of it");press("Undo");want(Value("Networks")==links && Value("TrustedNetworks")==safe,"Undo brings back only part of a network");
  hit("Trust Hotel");want(string.Join(" ",Trusted())=="Office Mum Hotel" && by("Trust Hotel")==null,"Trusting a linked network: "+Value("TrustedNetworks"));hit("Stop trusting Office");want(string.Join(" ",Trusted())=="Mum Hotel" && Value("Networks")==links,"No longer trusting it: "+Value("TrustedNetworks"));
  if(S(state,"network")!=""){press("Trust this network");want(Trusted().Contains("Home") && named("Trust this network")==null,"Trusting this network");}
  // Entry server rules open in the profile they come from, where they are set.
  Fresh(5,0);string from=RulesFrom();press("Change rules");Pump();Lay();want(page==1 && editor!=null && editor.Name==from,"Change rules opens "+(editor==null?"nothing":editor.Name)+", not "+from);editor=null;
  Fresh(5,0);Fake.SetValue("HKEY_CURRENT_USER\\"+HK+"\\Profiles","Travel","{\"where\":\"International\",\"relay\":{\"only\":\"NL\",\"exclude\":\"\"}}");Fake.SetValue("HKEY_CURRENT_USER\\"+HK,"LastProfile","\"Travel\"");press("Change rules");Pump();Lay();want(reads("Entry server only in (optional)"),"Change rules leaves the entry server closed");editor=null;
  Fresh(0,0);policy=Parse("{\"exclude\":\"FR\"}");UpdateOverview();Lay();if(Shows(filterRow)){press("See rules");want(page==5,"See rules opens "+Pages[page]);}else want(scene=="setup" || LastProfile()!="","The rules that still apply are not mentioned");policy=new Map();
  // The rule for names is there before saving.
  Fresh(1,1);want(reads(NameRule),"A new profile does not say which names are allowed");box("Profile name").Text="Hotel Wi-Fi";Lay();want(Under(content).OfType<TextBlock>().First(t=>t.Text==NameRule).Foreground==B(Amber),"A name that is not allowed is not marked");editor=null;
  Fresh(1,3);want(!reads(NameRule),"A name that is fine still gets the rule");editor=null;
  // Speed: a measured exit can be connected to, by its own ID or the one in the saved list. Without either there is no button.
  Catalog();File.WriteAllText(Path.Combine(dir,"catalog","exits.json"),"{\"exits\":[{\"id\":\"mullvad-fr-par-wg-001\",\"provider_id\":\"fr-par-wg-001\"}]}");
  Action speed=()=>{Fresh(0,0);Save("Benchmarks",new[]{"nl-ams-wg-006|","ie-dub-wg-101|mullvad-ie-dub-wg-101","fr-par-wg-001|","de-fra-wg-402|"}.Select(x=>new Map{{"time",Now},{"relay","BRU-001"},{"exit",x.Split('|')[0]},{"id",x.Split('|')[1]},{"ms",30},{"failed",0},{"attempts",5}}).ToArray());Open(3);UpdatePage();Lay();};
  speed();bool on=S(state,"state")=="connected";want(string.Join(" ",speedGo.Select(g=>g.Key))==(S(state,"server")==""?"":"nl-ams-wg-006 ")+"ie-dub-wg-101 fr-par-wg-001","Exits that can be connected to: "+string.Join(" ",speedGo.Select(g=>g.Key)));
  if(on)want(speedGo[0].Value.Content as string=="In use" && !speedGo[0].Value.IsEnabled,"The exit in use can be connected to again");
  if(ready && !busy)foreach(var (n,id) in new[]{("Connect to Dublin","mullvad-ie-dub-wg-101"),("Connect to Paris","mullvad-fr-par-wg-001")}){speed();hit(n);var sent=File.Exists(F("request.json"))?Parse(File.ReadAllText(F("request.json"))):new Map();want(S(sent,"action")=="connectExit" && S(sent,"exit")==id,n+" asks for "+Json.Serialize(sent));}
  // Route history: cities, with the servers when pointing at them, and a title that fits the checks.
  File.WriteAllLines(F("routes.ndjson"),new[]{"BRU-001 nl-ams-wg-006","BRU-002 nl-ams-wg-006","BRU-001 ie-dub-wg-101"}.Select((x,i)=>Json.Serialize(new Map{{"ms",30+i},{"time",Now-60000+i*20000},{"entry","BE"},{"country","NL"},{"relay",x.Split(' ')[0]},{"exit",x.Split(' ')[1]}})));
  File.WriteAllText(Path.Combine(dir,"catalog","relays.json"),"[{\"id\":\"BRU-001\",\"country_code\":\"be\",\"city_code\":\"bru\"},{\"id\":\"BRU-002\",\"country_code\":\"be\",\"city_code\":\"bru\"}]");cities=null;
  Open(4);Lay();foreach(var x in Folded())((Action)x.Tag)();Lay();var lines=reachRows.Children.OfType<Grid>().Select(g=>(TextBlock)g.Children[1]).ToList();
  want(string.Join("|",lines.Select(t=>t.Text))=="Brussels 001 → Dublin|Brussels 002 → Amsterdam|Brussels 001 → Amsterdam" && lines[0].ToolTip as string=="BRU-001 → ie-dub-wg-101","The routes: "+string.Join("|",lines.Select(t=>t.Text)));
  want(historyTitle.Text=="Latency in the last minute" && scaleTop.Text=="50 ms" && scaleHalf.Text=="25","The chart: "+historyTitle.Text+" "+scaleTop.Text+" "+scaleHalf.Text);
  Directory.Delete(Path.Combine(dir,"catalog"),true);File.Delete(F("routes.ndjson"));cities=null;relayCity.Clear();
  foreach(var (n,ago,says) in new[]{(60,1180000L,"Latency in the last 20 minutes"),(60,30000000L,"Latency in the latest 60 checks"),(1,5000L,"Latency in the last minute"),(1,9000000L,"Latency in the latest check"),(9,170000L,"Latency in the last 3 minutes")})want(HistoryTitle(n,Now-ago,Now)==says,"The title of the chart: "+HistoryTitle(n,Now-ago,Now)+", not "+says);
  foreach(var (most,top) in new[]{(31.0,50.0),(50,50),(51,100),(180,200),(500,500),(730,1000)})want(ScaleTop(most)==top,"The scale for "+most+" ms: "+ScaleTop(most));
  // Shortcuts that are not set say so.
  if(Os.Win){Fresh(6,0);Save("Hotkeys",new Map{{"connect","Ctrl+Alt+H"}});Open(6);Lay();want(Under(content).OfType<TextBlock>().Count(t=>Shows(t) && t.Text=="Not set")==ShortcutIds.Length-1,"Empty shortcuts do not say that they are not set");}
  editor=null;Fake.Answer=-1;
 }
 string before,after;
 void Around(Action a){notice.Text="";before=Look();a();Pump();
  // What follows once Windows has asked for permission.
  for(var w=Stopwatch.StartNew();installing && w.ElapsedMilliseconds<5000;Pump())System.Threading.Thread.Sleep(20);
  Lay();after=Look();}
 void PressAll(string which){
  scene=which;Directory.CreateDirectory(dir);Build();window.WindowStartupLocation=WindowStartupLocation.Manual;window.Position=new PixelPoint(-9000,0);window.ShowInTaskbar=window.ShowActivated=false;window.Show();tray=new Forms.NotifyIcon();
  to=new StreamWriter(Path.Combine(Fake.Folder,"result.txt"));int pressed=0;
  var views=NavOrder.Select(p=>new[]{p,0}).Concat(Enumerable.Range(0,Steps.Length).Select(i=>new[]{WelcomePage,i})).ToList();
  views.InsertRange(1,new[]{1,2,3,4}.Select(i=>new[]{1,i}));
  foreach(var v in views.Where(v=>v[0]!=WelcomePage).ToList()){Fresh(v[0],v[1]);if(Folded().Count>0)views.Add(new[]{v[0],v[1]+100});}
  bool brief=scene=="tips" || scene=="hosts";if(brief)views=views.Take(1).ToList();
  foreach(var v in views){
   string where=Pages[v[0]]+(v[0]==WelcomePage?" "+(v[1]+1):v[0]==1 && v[1]%100>0?" form "+v[1]%100:"")+(v[1]>=100?" unfolded":"");
   // Unfolded, only what was hidden before.
   var before1=new HashSet<string>();if(v[1]>=100){Fresh(v[0],v[1]-100);before1.UnionWith(Targets().Select(Words));}Fresh(v[0],v[1]);
   var seen=Under(Find<Grid>("Root")).Where(Shows).SelectMany(e=>new[]{e is TextBlock?((TextBlock)e).Text:e is ContentControl?((ContentControl)e).Content as string:null,e.ToolTip as string}).Where(x=>!string.IsNullOrEmpty(x)).Distinct();
   var orange=new[]{content,Find<StackPanel>("PageActions")}.SelectMany(Under).OfType<Button>().Where(b=>Shows(b) && ReferenceEquals(b.Background,B("#FF6025"))).Select(Words).ToList();
   if(orange.Count>1)to.WriteLine("BUG\t"+scene+"\t"+where+"\tMore than one orange button: "+string.Join(", ",orange));
   foreach(var x in seen)to.WriteLine("TEXT\t"+scene+"\t"+where+"\t"+x.Replace("\n"," "));
   var first=Targets();
   // Described first: a press changes the page.
   var plan=first.Select((c,i)=>{string what=Words(c);int options=c is ComboBox?Math.Min(4,((ComboBox)c).Items.Count):1;
    // The place you are in already, and a choice that is made already.
    bool quiet=what.EndsWith(", chosen'") || Equals(c.Tag,"on") || (c is RadioButton && ((RadioButton)c).IsChecked==true) || what.Contains("'Send to tray'") || c.Name=="Tray" || c.Name=="Mini";
    return new{I=i,What=what,Options=options,Quiet=quiet || c is ComboBox,List=c is ComboBox};}).Where(c=>!before1.Contains(c.What)).ToList();
   foreach(var c in plan){int i=c.I;
    for(int o=0;o<c.Options;o++){
     int option=o;pressed++;
     Report1(where,c.What+(c.List?" option "+o:""),()=>{
      Fresh(v[0],v[1]);var all=Targets();if(i>=all.Count)throw new Exception(where+" is not the same twice");var x=all[i];
      if(x is ComboBox && ((ComboBox)x).SelectedIndex==option){before=after="";return;}
      Around(()=>{
       if(x is ComboBox){((ComboBox)x).SelectedIndex=option;return;}
       if(x is ToggleButton)((ToggleButton)x).IsChecked=x is RadioButton || ((ToggleButton)x).IsChecked!=true;
       x.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      });
     },c.Quiet);
    }
   }
  }
  // The guide's own steps.
  if(scene=="tips"){Fresh(WelcomePage,0);wantKill=true;Fake.Answer=0;Begin();var names=tasks.Select(t=>t.Name).ToList();for(int i=0;i<names.Count;i++){int n=i;Report1("Guide",names[n],()=>{Fresh(WelcomePage,0);wantKill=true;Begin();var all=tasks;Around(()=>Safe(all[n].Go));},false);}}
  
  if(brief){Finish(pressed);return;}
  // What a second press reaches: the report is copied exactly as it is shown, and the whole timeline can be opened.
  Action<bool,string> want=(ok,what)=>{if(!ok)to.WriteLine("BUG\t"+scene+"\t"+what);};
  Func<string,Button> named=n=>Targets().OfType<Button>().FirstOrDefault(b=>b.Content as string==n);
  Action<string> press=n=>{pressed++;var it=named(n);if(it==null){want(false,"No button "+n+" on "+Pages[page]);return;}it.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Lay();};
  // A named profile on Overview: its tags open and close, and its options can be taken over, after asking when that replaces something.
  string hk="HKEY_CURRENT_USER\\"+HK,travel="{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"FR\",\"relay\":{\"only\":\"\",\"exclude\":\"FR\"},\"privacy\":true,\"test\":true,\"strict\":true,\"separate\":true,\"owned\":true}";
  Action<string> chosen=mine=>{Fresh(0,0);Fake.SetValue(hk+"\\Profiles","Travel",travel);if(mine!="")Fake.SetValue(hk+"\\Profiles",Mine,mine);Fake.SetValue(hk,"LastProfile","\"Travel\"");Open(0);if(Shows(routeFold)){want(foldName.Text=="Travel" && foldLine.Text=="Both hops outside my country","The profile in one line: "+foldName.Text+", "+foldLine.Text);OpenRoute();}Lay();};
  Func<string> own=()=>Fake.GetValue("HKEY_CURRENT_USER\\"+HK+"\\Profiles",Mine,"") as string;
  // The slow limit is saved as it is typed, when it can be used.
  Fresh(6,0);slowPercent.Text="70";want(Value("SlowPercent")=="70" && Value("SlowExtraMs")=="20","The slow limit as typed");slowPercent.Text="7000";slowExtra.Text="";want(Value("SlowPercent")=="70" && Value("SlowExtraMs")=="20" && limitExample.Text.StartsWith("Not saved"),"A slow limit that cannot be used");
  // Speed: five results, then all.
  foreach(int n in new[]{5,6,40}){
   Fresh(0,0);Fake.SetValue("HKEY_CURRENT_USER\\"+HK,"Benchmarks",Json.Serialize(Enumerable.Range(0,n).Select(i=>new Map{{"time",Now-i*60000},{"relay","R"+i},{"exit","x"},{"ms",30},{"jitter",1},{"failed",0},{"attempts",5}}).ToArray()));Open(3);Lay();
   Func<int> lines=()=>Under(content).OfType<TextBlock>().Where(Shows).Count(t=>t.Text.EndsWith(" → x"));int few=lines();if(n>5)press("Show more");
   want(few==5 && lines()==Math.Min(n,30) && named("Show more")==null,n+" results: "+few+" and then "+lines());
  }
  // The table names cities, with a number where the list has two exits in one. The servers show when pointing at them.
  Catalog();Fresh(0,0);Fake.SetValue("HKEY_CURRENT_USER\\"+HK,"Benchmarks",Json.Serialize(new[]{"BRU-001 nl-ams-wg-006","PAR-002 nl-ams-wg-101","BRU-001 ie-dub-wg-101","XXX-001 zz-abc-wg-001"}.Select(r=>new Map{{"time",Now},{"relay",r.Split(' ')[0]},{"exit",r.Split(' ')[1]},{"ms",30},{"failed",0},{"attempts",5}}).ToArray()));Open(3);Lay();
  var named2=Under(content).OfType<TextBlock>().Where(Shows).Where(t=>t.Text.Contains(" → ") && t.ToolTip!=null).ToList();
  want(string.Join("|",named2.Select(t=>t.Text))=="Brussels → Amsterdam 006|Paris → Amsterdam 101|Brussels → Dublin|XXX-001 → zz-abc-wg-001","The cities in the speed table: "+string.Join("|",named2.Select(t=>t.Text)));
  want(named2.Count>0 && (named2[0].ToolTip as string)=="Entry server BRU-001\nExit nl-ams-wg-006","The servers behind the cities");
  Directory.Delete(Path.Combine(dir,"catalog"),true);cities=null;relayCity.Clear();
  want(Find<TextBlock>("VersionText").Text.EndsWith("v"+System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3)),"The version is not in the corner");
  // Reconnecting is offered while a change waits for it, and not before or after.
  if(scene=="connected"){
   Fresh(ObscuraPage,0);want(named("Reconnect to apply")==null,"Reconnecting is offered without a change");
   Action<string,string> done=(stage,mode)=>{ObscuraDone(new Map{{"stage",stage},{"mode",mode}});UpdateObscura();Lay();};
   done("obscura","quantum");want(named("Reconnect to apply")!=null,"A change does not offer to reconnect");done("obscura","quantum");want(named("Reconnect to apply")==null,"It is still offered after changing it back");
   done("obscura","lan");want(named("Reconnect to apply")==null,"Local networks need no reconnect");
   done("obscura","padding");press("Reconnect to apply");want(File.Exists(F("request.json")) && S(Parse(File.ReadAllText(F("request.json"))),"name")=="reconnect","Reconnecting to apply a change");
   busy=false;done("obscura","tcp");done("connected","");want(named("Reconnect to apply")==null,"It is still offered after connecting");
   // How protected the connection is: only from a check of this exit and these DNS servers, in the last day.
   string dns1=S(Dns,"provider");Func<Map> passed=()=>new Map{{"time",Now},{"server","nl-ams-wg-006"},{"dns",dns1},{"mullvad",true},{"dnsOk",true},{"checked",2},{"ipv6","none"}};
   Func<Action<Map>,string,string> glance=(change,kill)=>{Fresh(0,0);var r=passed();change(r);Save("PrivacyReport",r);state["killSwitch"]=kill;UpdateOverview();return checkText.Text;};
   want(glance(r=>{},"on")=="Protected: 4 of 4 checks","All checks passed: "+checkText.Text);want(glance(r=>{},"off")=="3 of 4 checks passed","Without the kill switch: "+checkText.Text);
   want(glance(r=>r["ipv6"]="leak","on")=="One thing to look at","With an IPv6 leak: "+checkText.Text);want(glance(r=>{r["dnsOk"]=false;r["mullvad"]=false;},"on")=="2 things to look at","With two problems: "+checkText.Text);
   foreach(var (k,v) in new (string,object)[]{("server","ie-dub-wg-101"),("dns","quad9"),("time",Now-90000000L),("dns","")})want(glance(r=>r[k]=v,"on")==CheckNow,"An old check still counts, by its "+k+": "+checkText.Text);
   KeepPrivacy(new Map{{"time",Now},{"exit","mullvad-nl-ams-wg-006"},{"mullvad",true},{"dnsOk",true},{"checked",2},{"ipv6","vpn"}});state["killSwitch"]="on";UpdateOverview();want(checkText.Text=="Protected: 4 of 4 checks","A check that has just ended: "+checkText.Text);
   foreach(var (rules,says) in new[]{("{}","Entry in any country"),("{\"only\":\"CZ,PL\",\"exclude\":\"CH\",\"strict\":true}","Entry in Czechia or Poland  ·  Strict mode"),("{\"exclude\":\"FR\"}","Entry not in France"),("{\"only\":\"BE,CZ,PL\"}","Entry in 3 countries"),("{\"relay\":\"BRU-001\",\"only\":\"BE\"}","Entry server BRU-001")})want(RulesText(Parse(rules))==says,"The entry rules "+rules+": "+RulesText(Parse(rules)));
  }
  // The connection settings are one line while connected, and open for a change. The kill switch can be turned on where it says it is off.
  if(scene=="connected"){
   Fresh(0,0);want(Shows(routeFold) && !Shows(routeFields) && foldName.Text==Shown(LastProfile()),"The connection settings are not one line while connected: "+foldName.Text);
   press("Change");want(!Shows(routeFold) && Shows(routeFields),"Change does not open the connection settings");UpdatePage();Lay();want(Shows(routeFields),"The connection settings close by themselves");
   Fresh(0,0);state["killSwitch"]="off";Save("KillTip",1);UpdateOverview();Lay();want(ReferenceEquals(killStatus.Foreground,B(Amber)),"A kill switch that is off is not amber");
   if(Os.Win){want(Shows(killOn) || Shows(killTip),"The kill switch cannot be turned on from Overview");want(!(Shows(killOn) && Shows(killTip)),"The kill switch is offered twice");}
   state["killSwitch"]="on";UpdateOverview();Lay();want(!Shows(killOn) && !ReferenceEquals(killStatus.Foreground,B(Amber)),"A kill switch that is on still asks for something");
   Fresh(DnsPage,0);want(!dnsApply.IsEnabled,"Apply is offered for the DNS provider in use");
   pressed++;named("Compare speeds").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Lay();want(page==3 && Shows(dnsSpeed) && dnsSpeed.IsEnabled,"Compare speeds does not open the DNS speed test");
  }
  if(scene=="disconnected"){Fresh(0,0);want(!Shows(routeFold) && Shows(routeFields),"The connection settings are folded while disconnected");}
  // What the bar at the bottom says is next.
  {var at=new DateTime(2026,3,2,8,0,0);Func<DateTime,long> ms=t=>new DateTimeOffset(t).ToUnixTimeMilliseconds();var list2=SchedulesIn("[{\"id\":\"a1\",\"time\":\"09:00\",\"days\":\"1111111\",\"kind\":\"connect\",\"profile\":\"Work\",\"on\":true}]");var no=new List<Map>();
   foreach(var (list3,rotate,says2) in new[]{(list2,0L,"Connects with Work at 09:00"),(list2,ms(at.AddMinutes(30)),"New exit after 08:30"),(list2,ms(at.AddHours(2)),"Connects with Work at 09:00"),(no,ms(at.AddMinutes(-5)),"New exit once the connection is quiet"),(no,0L,"")})want(NextUp(list3,rotate,at)==says2,"Next: "+NextUp(list3,rotate,at)+", not "+says2);}
  // So can an entry of every other list, in its place, until the list changes or the page is left.
  foreach(var (key,at,raw,label) in new[]{("AppProfiles",AutoPage,"[{\"app\":\"a.exe\",\"profile\":\"Work\",\"auto\":true},{\"app\":\"b.exe\",\"profile\":\"Work\",\"auto\":false},{\"app\":\"c.exe\",\"profile\":\"Travel\",\"auto\":true}]","Remove b.exe"),
   ("Schedules",AutoPage,"[{\"id\":\"a1\",\"time\":\"09:00\",\"days\":\"1100000\",\"kind\":\"connect\",\"profile\":\"Work\",\"on\":true},{\"id\":\"a2\",\"time\":\"07:00\",\"days\":\"0010000\",\"kind\":\"connect\",\"profile\":\"\",\"on\":false}]","Remove 07:00"),
   ("Networks",2,"[{\"network\":\"Home\",\"profile\":\"Work\"},{\"network\":\"Office\",\"profile\":\"Travel\"}]","Remove Office"),("TrustedNetworks",2,"[\"One\",\"Two\",\"Three\"]","Remove Two")}){
   Action again=()=>{Fresh(at,0);Save(key,Json.Deserialize<object>(raw));Open(at);Lay();};
   Action drop2=()=>{pressed++;var b=Targets().OfType<Button>().FirstOrDefault(x=>(AutomationProperties.GetName(x)??"")==label);want(b!=null,"No button "+label);if(b==null)return;b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Lay();};
   again();string full=Value(key),page0=Look();drop2();string less=Value(key);want(less!=full && named("Undo")!=null,"Removing from "+key+" offers no Undo");
   Open(at);Lay();want(named("Undo")!=null,"Undo in "+key+" goes away by itself");
   press("Undo");want(Value(key)==full && Look()==page0 && named("Undo")==null,"Undo in "+key+" gives something else back: "+Value(key));
   again();drop2();Open(0);Open(at);Lay();want(named("Undo")==null && Value(key)==less,"Undo in "+key+" stays after leaving the page");
   again();drop2();Save(key,new object[0]);Open(at);Lay();want(named("Undo")==null,"Undo in "+key+" stays after the list changed");
  }
  Added(want,press,named,()=>pressed++);
  // One country at a time: a double-click or a second Enter adds nothing else, and an empty field has no country ready.
  Fresh(1,3);{
   var search=content.GetVisualDescendants().OfType<TextBox>().First(x=>AutomationProperties.GetName(x)=="Never use on either hop");var spot=search.GetVisualAncestors().OfType<StackPanel>().First(x=>x.Children.OfType<Popup>().Any());
   var list1=spot.Children.OfType<Popup>().First();Func<StackPanel> rows1=()=>(StackPanel)((ScrollViewer)((Border)list1.Child).Child).Content;
   Func<string> has=()=>string.Join(",",spot.GetVisualDescendants().OfType<Button>().Select(b=>(AutomationProperties.GetName(b)??"").Replace("Remove ","")));
   Action<Key> key1=k=>{pressed++;search.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=k,Source=search});Pump();Lay();};
   Func<Control,bool> push=on=>{pressed++;var e=new PointerPressedEventArgs(on,new Pointer(1,PointerType.Mouse,true),on,new Point(5,5),0,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None);on.RaiseEvent(e);Pump();Lay();return e.Handled;};
   Action hit=()=>push(rows1().Children[0]);
   string none=has();search.Focus();Pump();key1(Key.Down);key1(Key.Escape);search.Text="";Pump();
   key1(Key.Enter);want(has()==none,"Enter in an empty field adds "+has());
   search.Text="germ";Pump();Lay();if(!list1.IsOpen){key1(Key.Down);}want(rows1().Children.Count==1,"Countries for germ: "+rows1().Children.Count);
   key1(Key.Enter);string one1=has();want(one1!=none && one1.Contains("Germany") && !list1.IsOpen,"Enter on Germany: "+one1+(list1.IsOpen?", and the list is still open":""));
   key1(Key.Enter);key1(Key.Enter);want(has()==one1,"A second Enter also adds: "+has());
   search.Text="swed";Pump();Lay();if(!list1.IsOpen)key1(Key.Down);hit();string two1=has();want(two1.Contains("Sweden") && !list1.IsOpen,"A press on Sweden: "+two1);
   var under=content.GetVisualDescendants().OfType<CheckBox>().First();bool was1=under.IsChecked==true;want(push(under) && under.IsChecked==was1 && has()==two1,"The second press of a double-click does something: "+has());
   key1(Key.Enter);want(has()==two1,"Enter after a press also adds: "+has());
   key1(Key.Down);want(list1.IsOpen,"The list does not open again");key1(Key.Escape);
  }
  // Asking for a check from Overview starts it. The active profile reconnects.
  if(scene=="connected"){
   Fresh(0,0);var ask1=(Button)checkText.Parent.Parent;want(checkText.Text==CheckNow,"The check is not offered: "+checkText.Text);pressed++;ask1.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Lay();
   want(page==CheckPage && File.Exists(F("request.json")) && S(Parse(File.ReadAllText(F("request.json"))),"action")=="privacy","Check now does not check");
   Fresh(1,0);want(Targets().OfType<Button>().Count(b=>b.Content as string=="Reconnect")==(InUse()==""?0:1),"The active profile does not say Reconnect");
  }
  // A favourite that was removed can be put back in its place, until the list changes or the page is left.
  string hkcu="HKEY_CURRENT_USER\\"+HK;Func<string> kept4=()=>string.Join(" ",Favourites().Select(f=>S(f,"server")));
  Func<string,string> fav=c=>"{\"id\":\"mullvad-"+c+"\",\"server\":\""+c+"\",\"city\":\""+c+"\",\"country\":\"IE\"}";
  Action<int> three=n=>{Fresh(0,0);Fake.SetValue(hkcu,"Favourites","["+string.Join(",",new[]{"aaa","bbb","ccc"}.Take(n).Select(fav))+"]");Open(0);Lay();};
  Action<string> drop1=n=>{pressed++;Targets().OfType<Button>().First(b=>(AutomationProperties.GetName(b)??"")=="Remove "+n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Lay();};
  foreach(string n in new[]{"aaa","bbb","ccc"}){three(3);drop1(n);want(!kept4().Contains(n) && named("Undo")!=null,"Removing "+n+": "+kept4());UpdateFavourites();Lay();want(named("Undo")!=null,"Undo goes away by itself");press("Undo");want(kept4()=="aaa bbb ccc" && named("Undo")==null,"Putting "+n+" back: "+kept4());}
  three(3);drop1("aaa");drop1("bbb");press("Undo");want(kept4()=="bbb ccc","Only the last one comes back: "+kept4());
  three(1);drop1("aaa");want(kept4()=="" && named("Undo")!=null,"Removing the only one");press("Undo");want(kept4()=="aaa","Putting the only one back: "+kept4());
  three(3);drop1("bbb");Open(1);Open(0);Lay();want(named("Undo")==null && kept4()=="aaa ccc","Undo stays after leaving the page");
  if(scene=="connected"){
   three(3);drop1("bbb");press("Add this exit");want(named("Undo")==null && kept4()=="aaa ccc nl-ams-wg-006","Undo after adding another: "+kept4());
   // The list of profiles says which one the connection was made with, also when that changes while it is open.
   Func<string> inUse=()=>string.Join(" ",useTags.Where(t=>Shows(t.Value)).Select(t=>t.Key));
   Action<string,string> madeWith=(x,p)=>{Fake.SetValue(hkcu,"ActiveProfile","{\"exit\":\""+x+"\",\"profile\":\""+p+"\"}");UpdatePage();Lay();};
   Fresh(1,0);want(inUse()=="Travel","The profile in use: "+inUse());
   madeWith("mullvad-nl-ams-wg-006","work");want(inUse()=="Work","The profile in use in other capitals: "+inUse());
   madeWith("mullvad-nl-ams-wg-006","");want(inUse()=="","A favourite uses no profile: "+inUse());
   madeWith("mullvad-ie-dub-wg-101","Work");want(inUse()=="","A profile of another exit: "+inUse());
   madeWith("mullvad-nl-ams-wg-006","Gone");want(inUse()=="","A profile that is gone: "+inUse());
   madeWith("mullvad-nl-ams-wg-006","Travel");state["state"]="disconnected";UpdatePage();Lay();want(inUse()=="","A profile in use while disconnected: "+inUse());
   Fresh(1,0);Fake.SetValue(hkcu+"\\Profiles",Mine,"{\"where\":\"Abroad\"}");madeWith("mullvad-nl-ams-wg-006",Mine);want(inUse()==Mine,"My settings in use: "+inUse());
  }
  // What the texts say fits the moment.
  if(scene=="connected"){
   Func<string,bool> says=t=>{Lay();return Under(Find<Grid>("Root")).OfType<TextBlock>().Any(x=>Shows(x) && (x.Text??"").StartsWith(t));};
   Fresh(0,0);state=new Map{{"state","connecting"},{"time",Now},{"killSwitch","off"}};UpdatePage();want(!says("Waiting for the background monitor") && says("Obscura is trying to connect"),"While Obscura connects by itself: "+connectionDetail.Text);
   Fresh(CheckPage,0);want(says("Not checked yet."),"Connected, and Checks says to connect first");state["state"]="disconnected";UpdatePage();want(says("Not checked yet. Connect first."),"Disconnected, and Checks does not say to connect first");
   if(Os.Win){Fresh(5,0);want(says("Turn the kill switch off to change this")==!killLan.IsEnabled,"The text under the kill switch, which is "+(killBox.IsChecked==true?"on":"off"));}
   want(KillHint(true).StartsWith("Turn the kill switch off") && !KillHint(false).Contains("Turn the kill switch off"),"When it says to turn the kill switch off");
   want(OfferText(new Map{{"app","game.exe"},{"profile",""},{"city","Oslo"},{"opened",false}})=="game.exe has closed. Switch back to your exit in Oslo?","The question about going back to a favourite");
   Fresh(0,0);Save("NetworkGuard",1);var kept1=ReadBackup(BackupText(new KeyValuePair<string,Map>[0],new List<Map>(),Value));want(S(kept1.Settings,"NetworkGuard")=="1","A backup leaves out connecting on networks that are not trusted");
  }
  // The menu beside the blocked entry servers.
  foreach(string item in new[]{"Update server list","Restore defaults"}){string name=item;pressed++;Report1("Kill switch",name,()=>{Fresh(5,0);var drop=(ContextMenu)Under(content).OfType<Button>().Select(b=>b.DataContext).First(x=>x is ContextMenu);Around(()=>drop.Items.OfType<MenuItem>().First(x=>x.Header as string==name).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));},false);}
  // The kill switch goes back after a no, and shows what was asked for after a yes.
  if(Os.Win && (scene=="connected" || scene=="disconnected"))foreach(int answer in new[]{-1,0}){
   Fresh(5,0);Fake.Answer=answer;killBox.IsChecked=true;Pump();want((killBox.IsChecked==true)==(answer==0) && File.Exists(F("request.json"))==(answer==0),"The kill switch after answer "+answer);
   UpdateKill();want((killBox.IsChecked==true)==(answer==0),"The kill switch a second later");
  }
  // It also shows the right thing while the question is open, while Windows works on it, and on a page that is opened meanwhile.
  if(Os.Win && scene=="connected"){
   bool? during=null;Fresh(5,0);Fake.Answer=0;Fake.Asked=()=>{UpdateKill();during=killBox.IsChecked;};killBox.IsChecked=true;Pump();Fake.Asked=null;
   want(during==true,"The kill switch goes back while its question is open");
   Open(0);Open(5);want(killBox.IsChecked==true,"The kill switch looks off on a page opened while it is being turned on");
   busy=false;UpdateKill();want(killBox.IsChecked==false,"The kill switch looks on after turning it on failed");
  }
  if(Os.Win && scene=="blocked"){
   Fresh(5,0);installing=true;Open(5);want(killBox.IsChecked==true,"The kill switch looks off while something is installed");installing=false;
   Fresh(5,0);busy=true;lastAction="killswitch";Open(5);want(killBox.IsChecked==true,"The kill switch looks off while a key changes it");
   Fresh(5,0);killBox.IsChecked=false;want(installing || busy,"Turning it off was not asked for");want(killBox.IsChecked==false,"The kill switch jumps back while it is being turned off");Around(()=>{});
  }
  // A helper from another version: it asks for an update, not to set up everything again. Only in a folder of the test's own.
  if(Os.Win && scene=="setup" && Environment.GetEnvironmentVariable("HOPSCURA_HOME")!=null && !File.Exists(installed)){
   Fresh(0,0);want(link.Text=="Set up Hopscura" && toggle.Content as string=="Set up helper" && Shows(setupCard),"Setting up: "+link.Text);
   Directory.CreateDirectory(Path.GetDirectoryName(installed));File.WriteAllText(installed,"old");
   try{
    Fresh(0,0);want(link.Text=="Update the helper" && toggle.Content as string=="Update helper" && toggle.IsEnabled && !Shows(setupCard) && TrayStatus()=="Helper update needed","Updating: "+link.Text+", "+toggle.Content+", "+TrayStatus());
    Fresh(5,0);want(Shows(setup) && setup.Content as string=="Update helper" && HelperFirst.StartsWith("Update"),"Updating from another page: "+setup.Content);
   }finally{File.Delete(installed);}
  }
  if(Os.Win && scene=="setup"){Fresh(5,0);var i=killBox.Tag as Button;want(!killBox.IsEnabled && ToolTip.GetShowOnDisabled(i),"The explanation of the kill switch cannot be read before setup");}
  Fake.Answer=-1;
  // Staying with unsaved changes keeps them, wherever the way out was.
  foreach(string to1 in new[]{"Edit Work","Edit My settings",OwnedTitle}){
   Fresh(1,3);var field=Under(content).OfType<TextBox>().First();field.Text="Trip";Fake.Answer=-1;Fake.Log.Clear();Everything().First(x=>x.Title==to1).Go();Pump();
   want(Fake.Log.Any(l=>l.StartsWith("ask ")) && editor!=null && editor.Name=="Travel" && Under(content).OfType<TextBox>().First().Text=="Trip","Unsaved changes are lost by the search result "+to1);editor=null;
  }
  // A profile this version does not understand must not take the page with it.
  Fresh(0,0);Fake.SetValue(hk+"\\Profiles","Odd","{\"where\":\"Abroad\",\"dns\":{\"provider\":\"nobody\"}}");Fake.SetValue(hk+"\\Profiles","Broken","{");
  try{Open(1);Lay();want(Targets().OfType<Button>().Count(b=>(AutomationProperties.GetName(b)??"").StartsWith("Edit "))==5,"Not every profile is in the list");EditProfile("Odd");Lay();editor=null;EditProfile("Broken");Lay();editor=null;}catch(Exception e){want(false,"One odd profile breaks the list: "+e);}
  // Another name in the form is a new name everywhere, not a second profile.
  if(scene!="setup"){
   string root=hk+"\\Profiles";Func<string,string> reg=n=>Fake.GetValue(hk,n,"") as string??"";
   Action<string,string,int> rename=(from,name,answer)=>{EditProfile(from);Lay();Under(content).OfType<TextBox>().First().Text=name;Lay();Fake.Log.Clear();Fake.Answer=answer;press("Save profile");Fake.Answer=-1;};
   Action start=()=>{Fresh(1,0);Fake.SetValue(root,"Travel",travel);Fake.SetValue(hk,"LastProfile","\"Travel\"");Fake.SetValue(hk,"Networks","[{\"network\":\"Office\",\"profile\":\"Work\"},{\"network\":\"Hotel\",\"profile\":\"travel\"}]");
    Fake.SetValue(hk,"Schedules","[{\"id\":\"a1\",\"time\":\"08:30\",\"days\":\"1111100\",\"kind\":\"connect\",\"profile\":\"Travel\"},{\"id\":\"a2\",\"time\":\"09:30\",\"days\":\"1111100\",\"kind\":\"connect\",\"profile\":\"\"},{\"id\":\"a3\",\"time\":\"10:30\",\"days\":\"1111100\",\"kind\":\"dns\",\"provider\":\"quad9\"}]");};
   Func<string> uses=()=>string.Join(" ",Rows(reg("Networks")).Concat(Rows(reg("AppProfiles"))).Concat(Rows(reg("Schedules"))).Select(r=>S(r,"profile","-")));
   Func<string> olds=()=>string.Join(" ",Rows(reg("Renamed")).Select(r=>S(r,"from")+">"+S(r,"to")));
   start();string rest=reg("ActiveProfile").Replace("Travel","Trip");
   EditProfile("Travel");Lay();Func<bool> told=()=>Under(content).OfType<TextBlock>().Where(Shows).Any(t=>t.Text.StartsWith("Renames Travel"));want(!told(),"It speaks of renaming before the name is changed");Under(content).OfType<TextBox>().First().Text="Trip";Lay();want(told(),"It does not say that the profile is renamed");editor=null;
   rename("Travel","Trip",-1);
   want(string.Join(" ",Names())=="Trip Work" && S(Profile("Trip"),"where")=="Abroad" && Yes(Profile("Trip"),"strict"),"The profiles after a rename: "+string.Join(" ",Names()));
   want(uses()=="Work Trip Trip Trip  -" && S(Rows(reg("Networks"))[1],"network")=="Hotel" && Yes(Rows(reg("AppProfiles"))[0],"auto"),"What uses the profile after a rename: "+uses());
   want(LastProfile()=="Trip" && Json.Serialize(Parse(reg("ActiveProfile")))==Json.Serialize(Parse(rest)) && olds()=="Travel>Trip" && Called("travel")=="Trip" && notice.Text=="Renamed Travel to Trip","The rest after a rename: "+reg("ActiveProfile")+" "+olds()+" "+notice.Text);
   rename("Trip","Voyage",-1);want(olds()=="Travel>Voyage Trip>Voyage" && uses()=="Work Voyage Voyage Voyage  -","A second rename: "+olds()+" "+uses());
   rename("Voyage","Travel",-1);want(olds()=="Trip>Travel Voyage>Travel" && string.Join(" ",Names())=="Travel Work","Back to the first name: "+olds());
   rename("Travel","travel",-1);want(string.Join(" ",Names())=="travel Work" && LastProfile()=="travel" && uses()=="Work travel travel travel  -","Only capitals: "+string.Join(" ",Names())+" "+uses());
   start();rename("Travel","Work",-1);want(string.Join(" ",Names())=="Travel Work" && uses()=="Work travel Travel Travel  -" && olds()=="" && Fake.Log.Any(l=>l.Contains("Replace profile Work?")),"Saying no to a name that is taken: "+uses());editor=null;
   rename("Travel","Work",0);want(string.Join(" ",Names())=="Work" && Yes(Profile("Work"),"strict") && uses()=="Work Work Work Work  -" && olds()=="Travel>Work","Taking the name of another profile: "+uses()+" "+olds());
   EditProfile("Work");Lay();Fake.Answer=0;press("Delete profile");Fake.Answer=-1;want(olds()=="" && Names().Length==0,"An old name outlives its profile: "+olds());
   start();rename("Travel","Trip",-1);rename("","Travel",-1);want(olds()=="" && string.Join(" ",Names())=="Travel Trip Work" && uses()=="Work Trip Trip Trip  -","A new profile with the old name: "+olds()+" "+uses());
   start();rename("Travel","Travel",-1);want(olds()=="" && uses()=="Work travel Travel Travel  -","Saving without another name: "+uses());
   // Capitals: Windows finds a profile whatever they are, so the app has to as well.
   start();rename("Travel","work",0);want(string.Join(" ",Names())=="work" && LastProfile()=="work" && uses()=="Work work work work  -","The name of another profile in other capitals: "+string.Join(" ",Names())+" last "+LastProfile()+" "+uses());
   start();rename("","TRAVEL",0);want(string.Join(" ",Names())=="TRAVEL Work" && LastProfile()=="TRAVEL","A new profile over one in other capitals: "+string.Join(" ",Names())+" last "+LastProfile());
   start();Fake.SetValue(hk,"LastProfile","\"travel\"");want(LastProfile()=="Travel" && Called("travel")=="Travel","The last profile in other capitals: "+LastProfile());
   // The profile goes away while its form is open.
   start();EditProfile("Travel");Lay();Under(content).OfType<TextBox>().First().Text="Trip";Lay();new FakeKey(root).DeleteValue("Travel");press("Save profile");
   want(string.Join(" ",Names())=="Trip Work" && uses()=="Work Trip Trip Trip  -","Renaming one that is gone: "+string.Join(" ",Names())+" "+uses()+" "+notice.Text);editor=null;
   // Made with the terminal under an old name, then deleted here. The old name is not brought back to life.
   start();rename("Travel","Trip",-1);Fake.SetValue(root,"Travel",travel);EditProfile("Travel");Lay();Fake.Answer=0;press("Delete profile");Fake.Answer=-1;want(olds()=="","Deleting a profile leaves its name for another: "+olds());editor=null;
   start();rename("Travel","no good",-1);want(string.Join(" ",Names())=="Travel Work" && editor!=null,"A name that is not allowed");editor=null;
  }
  // Maximum privacy: saved as it is shown, and its list follows the settings of the PC without touching the form.
  Fresh(1,4);want(Names().Length==2,"Maximum privacy is saved before anyone chose to");
  Func<string,Button> offer1=t=>Targets().OfType<Button>().FirstOrDefault(b=>(AutomationProperties.GetName(b)??"")==t);Func<string,bool> can=t=>offer1("Turn on: "+t)!=null;string farOff="Turn off: Local networks "+(Os.Win?"behind your router":"outside the VPN");
  if(scene=="connected" || scene=="disconnected"){
   Under(content).OfType<TextBox>().First().Text="Mine-too";state["killSwitch"]=Os.Win?"off":"on";state["obscura"]=new Map{{"quantum",false},{"padding",true},{"lan",true}};UpdatePage();Lay();
   want(offer1(farOff)!=null,"Local networks cannot be turned off for maximum privacy");
   want(can("Kill switch")==Os.Win && can("Post-quantum tunnel") && !can("Packet padding") && can("New WireGuard key for every connection"),"What can be turned on for maximum privacy");
   state["killSwitch"]="on";((Map)state["obscura"])["quantum"]=true;((Map)state["obscura"])["lan"]=false;Save("KeyChange","connect");UpdatePage();Lay();
   want(!Targets().OfType<Button>().Any(b=>b.Content as string=="Turn on" || b.Content as string=="Turn off") && Under(content).OfType<TextBox>().First().Text=="Mine-too","What is on is still offered, or the form was lost");
  }
  if(scene=="connected"){
   Fresh(1,4);state["obscura"]=new Map{{"lan",true}};UpdatePage();Lay();pressed++;offer1(farOff).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
   var asked=File.Exists(F("request.json"))?Parse(File.ReadAllText(F("request.json"))):new Map();requests.Add(Json.Serialize(asked));
   want(S(asked,"action")=="obscura" && S(asked,"name")=="lan" && Equals(Val(asked,"on"),false),"Turning local networks off asked for "+Json.Serialize(asked));
  }
  Fresh(1,4);press("Save profile");want(Names().Contains(PrivateName) && Json.Serialize(CleanProfile(Profile(PrivateName)))==Json.Serialize(CleanProfile(PrivateProfile(Home()))),"Maximum privacy was saved as something else");editor=null;
  // Without a profile, Networks goes to the form.
  Fresh(0,0);foreach(var n in new[]{"Travel","Work"})FakeKey.All.Remove((hk+"\\Profiles|"+n));
  if(Names().Length==0){Open(2);Lay();press("Create profile");want(editor!=null && editor.Name=="","Create profile does not open the form");editor=null;}else want(false,"The profiles are still there: "+string.Join(" ",FakeKey.All.Keys.Take(4)));
  // Obscura's filters are there as soon as its DNS is chosen, because the text points at them.
  Fresh(7,0);bool hidden=!Shows(blockCard);dnsPick.List.SelectedIndex=0;Pump();Lay();want(hidden==(scene!="setup" && scene!="disconnected") && dnsPick.Id=="obscura" && Shows(blockCard),"The filters stay hidden after choosing Obscura DNS: "+hidden+" "+dnsPick.Id);
  // The menu is as large as the rest of the window.
  zoom=1.5;Fresh(5,0);var large=(ContextMenu)Under(content).OfType<Button>().Select(b=>b.DataContext).First(x=>x is ContextMenu);want(large.FontSize==21,"The menu ignores the text size");zoom=1;
  // A mistake inside a closed group opens it.
  Fresh(1,3);Func<bool> shut=()=>!Under(content).OfType<TextBlock>().Where(Shows).Any(t=>t.Text==HostTitle);want(shut(),"The groups start closed");
  Under(content).OfType<TextBox>().First(t=>(AutomationProperties.GetName(t)??"")==HostTitle).Text="Nobody";Fake.Answer=-1;press("Save profile");
  want(!shut() && notice.Text.StartsWith("Choose a company"),"A company that does not exist: "+notice.Text);editor=null;
  if(scene!="setup"){
   chosen("");Func<List<string>> words=()=>Under(content).OfType<TextBlock>().Where(Shows).Select(t=>t.Text).ToList();
   want(words().Contains("Avoids France") && words().Contains("Mullvad-owned") && !words().Contains("Strict mode"),"The tags of a profile");
   press("+2 more");want(words().Contains(OwnedTitle),"All of what a profile does");press("Show less");want(named("+2 more")!=null,"Closing it again");
   Fake.Answer=-1;press("Use as My settings");want(own()==travel && LastProfile()==Mine && !Fake.Log.Any(l=>l.StartsWith("ask ")),"Taking over a profile");
   want(Targets().OfType<CheckBox>().First(c=>c.Content as string==OwnedTitle).IsChecked==true,"My settings after that");
   string kept=travel.Replace("FR","DE");chosen(kept);press("Use as My settings");want(own()==kept && LastProfile()=="Travel" && Fake.Log.Any(l=>l.StartsWith("ask ")),"Saying no to replacing My settings");
   Fake.Answer=0;press("Use as My settings");want(own()==travel,"Saying yes to it");Fake.Answer=-1;
  }
  Fresh(BackupPage,0);want(named("Copy")==null && named("Hide")==null,"Copying before the report is shown");press("Show diagnostics");
  var report=Under(content).OfType<TextBox>().First(Shows);string shown=report.Text;
  want(shown.StartsWith("Hopscura ") && shown.Contains("Kill switch: ") && report.IsReadOnly,"The report is not shown");
  state["health"]="slow";press("Copy");want(Fake.Clipped==shown,"What was copied is not what was shown");
  press("Hide");want(!Under(content).OfType<TextBox>().Any(Shows) && named("Show diagnostics")!=null,"Hiding the report");
  foreach(var c in new[]{new[]{39,0},new[]{40,0},new[]{41,1},new[]{100,2}}){
   Fresh(0,0);File.WriteAllLines(EventFile,Enumerable.Range(0,c[0]).Select(n=>"{\"k\":\"dns\",\"t\":"+(Now-n*7200000L)+",\"text\":\"DNS number "+n+"\"}").Reverse());Open(ActivityPage);Lay();
   int times=0;for(;named("Show more")!=null;times++)press("Show more");
   var texts=Under(content).OfType<TextBlock>().Where(Shows).Select(t=>t.Text).ToList();var rows=texts.Where(t=>t.StartsWith("DNS number ")).ToList();
   want(times==c[1] && rows.SequenceEqual(Enumerable.Range(0,c[0]).Select(n=>"DNS number "+n)),c[0]+" events: "+rows.Count+" after "+times+" presses");
   var days=Enumerable.Range(0,c[0]).Select(n=>DayName(DateTimeOffset.FromUnixTimeMilliseconds(Now-n*7200000L).LocalDateTime)).Distinct().ToList();want(texts.Count(days.Contains)==days.Count,"A day has its heading twice");
  }
  // What the banner says at once, before the first look a second later.
  if(scene=="connected"){
   Fresh(0,0);press("Disconnect");want(link.Text=="Disconnecting…" && !toggle.IsEnabled,"After Disconnect the banner says "+link.Text);
   // A job that has ended counts as running for a moment longer. It must not look like a new one.
   foreach(var x in new[]{"disconnect|disconnected|Disconnecting…|Disconnected","connect|connected|Connecting…|Connected to Oslo","connect|error|Stopping…|"}){
    var p=x.Split('|');Fresh(0,0);busy=true;lastAction=p[0];runNow=new Map();stageNow=new Map{{"stage",p[1]},{"time",Now},{"city","Oslo"}};disconnecting=EndsOff();UpdateOverview();
    want(link.Text==p[2] && connectionDetail.Text==p[3],"When "+p[1]+" the banner says "+link.Text+" "+connectionDetail.Text);
    want(!toggle.IsEnabled,"A job that has ended can be cancelled: "+p[1]);want(p[1]!="connected" || StageDone()==1,"The bar goes back after connecting");Forget();
   }
   Fresh(0,0);state["network"]="";Open(2);want(networkLabel.Text.StartsWith("Waiting for a network"),"Without a network, Networks says '"+networkLabel.Text+"'");
  }
  // An address that is not finished is refused before Windows asks for permission, not after.
  if(scene=="connected" || scene=="disconnected")foreach(string half in new[]{"8.8.8","1","9.9.9.9, 1.1"}){
   Fresh(DnsPage,0);Fake.Log.Clear();Fake.Answer=0;dnsIps.Text=half;Safe(ApplyCustom);want(!installing && !Fake.Log.Any(l=>l.StartsWith("start") || l.StartsWith("ask ")) && notice.Text.StartsWith("Not a valid IP address"),"DNS server "+half+": "+notice.Text+" "+string.Join("; ",Fake.Log));
   for(var w=Stopwatch.StartNew();installing && w.ElapsedMilliseconds<5000;Pump())System.Threading.Thread.Sleep(20);Fake.Answer=-1;
  }
  // Keys for the window: a place, the next page in it, and out of a form without losing what was typed.
  Func<int,Key,ModifierKeys,int> go=(p,k,m)=>{Fresh(p,0);OnKey(k,m,k==Key.Tab);return page;};
  want(go(0,Key.D2,ModifierKeys.Control)==1 && go(0,Key.D3,ModifierKeys.Control)==AutoPage && go(0,Key.D5,ModifierKeys.Control)==CheckPage && go(0,Key.D7,ModifierKeys.Control)==6 && go(6,Key.NumPad1,ModifierKeys.Control)==0,"Ctrl and a number opens page "+page);
  want(go(0,Key.D8,ModifierKeys.Control)==0 && go(0,Key.D2,ModifierKeys.None)==0 && go(0,Key.D2,ModifierKeys.Control|ModifierKeys.Alt)==0,"Another key opens page "+page);
  want(go(AutoPage,Key.Tab,ModifierKeys.Control)==2 && go(2,Key.Tab,ModifierKeys.Control)==AutoPage && go(CheckPage,Key.Tab,ModifierKeys.Control|ModifierKeys.Shift)==3 && go(1,Key.Tab,ModifierKeys.Control)==1 && go(0,Key.Tab,ModifierKeys.Control)==0 && go(1,Key.Tab,ModifierKeys.None)==1,"Ctrl+Tab opens page "+page);
  Fresh(1,3);OnKey(Key.Escape,ModifierKeys.None,false);want(editor==null && page==1 && named("New profile")!=null,"Esc does not leave the form");
  foreach(var way in new[]{Key.Escape,Key.D1}){
   Fresh(1,3);Under(content).OfType<TextBox>().First().Text="Trip";Fake.Log.Clear();Fake.Answer=-1;OnKey(way,way==Key.Escape?ModifierKeys.None:ModifierKeys.Control,false);
   want(page==1 && editor!=null && Fake.Log.Any(l=>l.StartsWith("ask ")) && Under(content).OfType<TextBox>().First().Text=="Trip",way+" loses unsaved changes");editor=null;
  }
  // Search results, the tray menu, the mini window and shortcuts.
  Fresh(0,0);var hits=Everything().Select(h=>h.Title).ToList();
  foreach(var h in hits){pressed++;string title=h;Report1("Search",title,()=>{Fresh(0,0);var hit=Everything().First(x=>x.Title==title);Around(()=>Safe(hit.Go));},title=="Overview");}
  Func<Forms.ToolStripItemCollection> menu=()=>{var m=new Forms.ToolStripItemCollection();FillTray(m);return m;};
  Func<Forms.ToolStripItemCollection,List<Forms.ToolStripItem>> flat=m=>m.Cast<Forms.ToolStripItem>().SelectMany(x=>new[]{x}.Concat(x is Forms.ToolStripMenuItem?((Forms.ToolStripMenuItem)x).DropDownItems.Cast<Forms.ToolStripItem>():new Forms.ToolStripItem[0])).Where(x=>x.Enabled && !(x is Forms.ToolStripSeparator) && !(x is Forms.ToolStripMenuItem && ((Forms.ToolStripMenuItem)x).DropDownItems.Count>0) && !new[]{"Quit Hopscura","Show Hopscura","Mini window","Set up Hopscura"}.Contains(x.Text)).ToList();
  foreach(var text in flat(menu()).Select(x=>x.Text).ToList()){pressed++;string t=text;Report1("Tray",t,()=>{Fresh(0,0);var item=flat(menu()).First(x=>x.Text==t);Around(()=>item.Click(null,null));},false);}
  Report1("Mini window","main button",()=>{Fresh(0,0);MiniCard(()=>{},()=>{});Around(()=>miniGo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));},false);
  for(int n=1;n<=ShortcutIds.Length;n++){int k=n;pressed++;Report1("Shortcut",ShortcutNames[k-1],()=>{Fresh(0,0);bool h=false;Around(()=>OnShortcut(IntPtr.Zero,0x0312,new IntPtr(k),IntPtr.Zero,ref h));},false);}
  Finish(pressed);
 }
 void Finish(int pressed){
  foreach(var r in requests)to.WriteLine("REQUEST\t"+r);
  to.WriteLine("PRESSED\t"+pressed);to.Dispose();
 }
 internal int Pressed(string which){try{if(which.StartsWith("pictures="))return Pictures(which.Substring(9));if(which.StartsWith("docs="))return ForDocs(which.Substring(5));PressAll(which);return 0;}catch(Exception e){Console.WriteLine(e);return 1;}}
}
