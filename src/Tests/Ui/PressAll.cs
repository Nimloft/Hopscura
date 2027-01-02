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
 // What is typed in a question with a text box. Null is Cancel. One that is refused counts as Cancel too, with the reason in the log.
 public static string Typed,Pulls;
 public static string Type(string title,Action<string> check){Did("type "+title);if(Typed==null)return null;try{check(Typed);}catch(Exception e){Did("refused "+e.Message);return null;}return Typed;}
 public static string Pull(Action<int> percent){percent(50);if(Pulls==null)throw new Exception("Offline");return Pulls;}
 public static Action Asked;           // What happens while a question is open.
 public static int Choose(string message,string[] actions){if(Asked!=null)Asked();Did("ask "+message.Replace("\n"," ")+" ["+string.Join("|",actions)+"]");return Math.Min(Answer,actions.Length-1);}
}
partial class Desktop {
 const string Connected="{\"state\":\"connected\",\"exit\":\"mullvad-nl-ams-wg-006\",\"relay\":\"BRU-001\",\"relayCity\":\"Brussels\",\"relayCountry\":\"BE\",\"city\":\"Amsterdam\",\"country\":\"NL\",\"server\":\"nl-ams-wg-006\",\"transport\":\"quic\",\"route\":\"Match\",\"ms\":31,\"health\":\"ok\",\"ready\":true,\"baseline\":30,\"recent\":31,\"limit\":65,\"failedProbes\":0,\"probeWindow\":5,\"samples\":12,\"port\":53,\"killSwitch\":\"off\",\"network\":\"Home\",\"relayHost\":\"DataPacket\",\"exitHost\":\"DataPacket\",\"exitOwned\":false,\"exitRam\":true,\"obscura\":{\"signedIn\":true,\"active\":true,\"until\":1999000000000,\"renews\":1999000000000,\"quantum\":true,\"padding\":false,\"tcp\":false,\"smallMtu\":false,\"autoConnect\":false,\"lan\":false,\"keyAt\":1797900000000},\"dnsBlock\":{\"ad\":true},\"dns\":{\"provider\":\"controld-p2\",\"name\":\"Control D Free\",\"encrypted\":true,\"servers\":\"76.76.2.22;76.76.10.22\",\"health\":\"ok\"}}";
 static readonly string[] Scenes={"connected","disconnected","blocked","setup","busy"};
 string scene;
 void Seed(){
  Hopscura.Keyring.Writes=(n,k)=>false;Hopscura.Keyring.Reads=n=>"";Hopscura.Keyring.Drops=n=>{};Fake.Typed=Fake.Pulls=null;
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
 // Pressing "Text and window size" changes it for every check after that.
 void Plain(){if(zoom!=1){zoom=1;Scale(Find<Grid>("Root"));}}
 // Closing the window while it is maximised or minimised keeps the size it goes back to.
 void Place(Action<bool,string> want){
  // Two screens, the second one higher up and at 150%. Places are in pixels, sizes are not.
  var two=new[]{(new PixelRect(0,0,2560,1440),1.0),(new PixelRect(2560,-348,1440,2560),1.5)};Func<string,string> at=x=>{var n=Spot(x,two,920,720);return n==null?"none":string.Join(",",n);};
  foreach(var (saved,opens) in new[]{("500,260,1224,852,0","500,260,1224,852,0"),("2700,300,920,800,0","2700,300,920,800,0"),("2700,-300,1900,800,1","2700,-300,960,800,1"),("-900,100,1200,800,0","-900,100,1200,800,0"),
   ("500,-300,1200,800,0","none"),("500,1500,1200,800,0","none"),("3900,100,920,800,0","none"),("-1150,100,1200,800,0","none"),("9000,100,1200,800,0","none"),("0,0,1200","none")})want(at(saved)==opens,"A window saved at "+saved+" opens at "+at(saved)+", not "+opens);
  var was=window;const string spot="120,90,900,640,";
  foreach(var c in new[]{new{Start="0",To=WindowState.Maximized,End="1"},new{Start="1",To=WindowState.Maximized,End="1"},new{Start="0",To=WindowState.Minimized,End="0"},new{Start="0",To=WindowState.Normal,End="0"}}){
   Save("WindowSpot",spot+c.Start);window=new Window{Opacity=0,ShowInTaskbar=false,ShowActivated=false,WindowStyle=WindowStyle.None};
   try{
    PlaceWindow();window.Show();Pump();window.WindowState=c.To;Pump();KeepPlace();
    var a=Value("WindowSpot").Trim('"').Split(',').Select(int.Parse).ToArray();var b=(spot+c.End).Split(',').Select(int.Parse).ToArray();
    want(a.Zip(b,(x,y)=>Math.Abs(x-y)).All(d=>d<=2),"The window's place is lost: "+spot+c.Start+", then "+c.To+", was saved as "+string.Join(",",a));
    // Ending the app tells a window that has closed already to close again. It no longer knows where it was.
    string kept=Value("WindowSpot");window.Close();Pump();KeepPlace();want(Value("WindowSpot")==kept,"The window's place is lost after closing: "+kept+" became "+Value("WindowSpot"));
   }finally{window.Close();window=was;}
  }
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
 // Without the buttons of the window itself: Close would end the test. "frame" presses those.
 List<Control> Targets(){return Under(Find<Grid>("Root")).OfType<Control>().Where(c=>(c is Button || c is CheckBox || c is RadioButton || c is ComboBox) && c.IsEnabled && c.IsHitTestVisible && Shows(c) && c.TemplatedParent==null && !Find<StackPanel>("Captions").Children.Contains(c)).ToList();}
 // The lists the helper keeps, with a few places.
 void Catalog(){
  string to2=Path.Combine(dir,"catalog");Directory.CreateDirectory(to2);
  var all="be-bru Belgium Brussels 50.83 4.33|nl-ams Netherlands Amsterdam 52.35 4.92|ie-dub Ireland Dublin 53.35 -6.26|fr-par France Paris 48.86 2.35|de-fra Germany Frankfurt 50.11 8.68|gb-lon UK London 51.51 -0.09".Split('|').Select(x=>x.Split(' ')).ToList();
  Func<string,double> number=x=>double.Parse(x,System.Globalization.CultureInfo.InvariantCulture);
  File.WriteAllText(Path.Combine(to2,"mullvad.json"),Json.Serialize(new Map{{"locations",all.ToDictionary(x=>x[0],x=>(object)new Map{{"country",x[1]},{"city",x[2]},{"latitude",number(x[3])},{"longitude",number(x[4])}})}}));
  File.WriteAllText(Path.Combine(to2,"relays.json"),Json.Serialize(new[]{"BRU-001 be bru","PAR-002 fr par"}.Select(x=>x.Split(' ')).Select(x=>new Map{{"id",x[0]},{"country_code",x[1]},{"city_code",x[2]}}).ToArray()));
 }
 // The lines of a menu, and pressing one.
 string Choices(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();var menu=b.DataContext as ContextMenu;return menu==null?"":string.Join("|",menu.Items.OfType<MenuItem>().SelectMany(m=>m.Header is StackPanel?((StackPanel)m.Header).Children.OfType<TextBlock>().Select(x=>x.Text):new[]{m.Header as string}));}
 void Pick(Button b,string item){Choices(b);var it=((ContextMenu)b.DataContext).Items.OfType<MenuItem>().FirstOrDefault(m=>item.Equals(m.Header));if(it==null){to.WriteLine("BUG\t"+scene+"\tNo "+item+" in "+Choices(b));return;}it.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Pump();Lay();}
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
 // Fewer settings and places in 1.7.0. Nothing that protects goes away, and what is folded is still found.
 void Simpler(Action<bool,string> want,Action<string> press,Func<string,Button> named){
  string hk="HKEY_CURRENT_USER\\"+HK;Func<string,bool> box=n=>Under(content).OfType<CheckBox>().Any(c=>n.Equals(c.Content) && Shows(c));
  Func<string,bool> reads=n=>Under(content).OfType<TextBlock>().Any(t=>Shows(t) && t.Text==n);
  Fresh(6,0);want(!box("Bunny runs while connecting") && !box("Ask before changing entry"),"A setting that was removed is still there");
  // Changing entry always asks while the kill switch is off, also for someone who had turned that off.
  if(scene=="connected")foreach(string kill in new[]{"off","on"}){
   Fresh(0,0);Fake.SetValue(hk,"EntryWarning","0");state["killSwitch"]=kill;Fake.Answer=-1;Fake.Log.Clear();Safe(NewEntry);bool asked=Fake.Log.Any(l=>l.StartsWith("ask ")),sent=File.Exists(F("request.json"));
   want(asked==(kill=="off") && sent==(kill=="on"),"Changing entry with the kill switch "+kill+": "+(asked?"asked":"not asked")+", "+(sent?"sent":"not sent"));}
  if(scene=="connected"){Fresh(0,0);state["killSwitch"]="off";Fake.Answer=0;Fake.Log.Clear();Safe(NewEntry);want(File.Exists(F("request.json")) && Value("EntryWarning")=="" && !Fake.Log.Any(l=>l.Contains("Always")),"Continue does not change the entry, or stops asking");Fake.Answer=-1;}
  // An older backup with them can still be read.
  var kept=ReadBackup("{\"app\":\"Hopscura\",\"format\":1,\"settings\":{\"EntryWarning\":\"0\",\"Bunny\":\"0\",\"CloseToTray\":\"1\"}}").Settings;want(kept.Count==1 && S(kept,"CloseToTray")=="1","An old backup brings back "+Json.Serialize(kept));
  // Obscura: the rest is one press away, and says what is on.
  Fresh(ObscuraPage,0);want(box("Post-quantum tunnel") && !box("Packet padding") && reads(ExtrasTitle),"Settings → Obscura is not folded");
  if(state.Count>0){state["obscura"]=new Map{{"padding",true},{"tcp",true}};UpdateObscura();want(obscuraExtras.Words.Text=="On: Packet padding, TCP/TLS tunnel","The folded settings say "+obscuraExtras.Words.Text);state["obscura"]=new Map{{"padding",false}};UpdateObscura();want(obscuraExtras.Words.Text=="All off","The folded settings say "+obscuraExtras.Words.Text);}
  Fresh(ObscuraPage,100);want(new[]{"Packet padding","TCP/TLS tunnel","Small MTU compatibility"}.All(box) && !box(ObscuraRows.Last()[1]) && box("Connect when Obscura starts")!=Os.Win,"The settings of Obscura are not all there");
  // Kill switch first. The entry servers stay open when their answer arrives, and search opens what is folded.
  want(Groups[2][0]==5 && NavOrder.Count(p=>p==3)==0,"The order of the pages: "+string.Join(" ",NavOrder));
  Fresh(5,0);want(entryServers.Shown && named("Check blocked servers")!=null,"The entry servers are closed");entryServers.Show(false);want(named("Check blocked servers")==null && entryServers.Words.Text=="Any country","Closed, the entry servers do not say what is set: "+entryServers.Words.Text);
  foreach(string title in new[]{"Allowed entry servers",ExtrasTitle,ObscuraRows.Last()[1],DnsSpeedTitle}.Concat(Os.Win?new[]{"Keyboard shortcuts"}:new string[0])){Fresh(0,0);Everything().First(h=>h.Title==title).Go();Pump();Lay();var there=Titled(title);want(there!=null && Shows(there) && Under(content).OfType<Button>().Where(b=>b.Tag is Action && AutomationProperties.GetName(b)==title).All(b=>AutomationProperties.GetItemStatus(b)=="Open"),"Search does not show "+title);}
  // Tests is one page. A test that ends brings its results without clearing the rest.
  Fresh(CheckPage,0);want(reads("Privacy check") && reads("Why won't a site load?") && reads("Compare three routes") && reads("Speed of this exit"),"Tests is not one page");
  siteName.Text="example.com";var site=siteName;Save("Benchmarks",new[]{new Map{{"time",Now},{"relay","BRU-001"},{"exit","nl-ams-wg-006"},{"ms",30},{"failed",0},{"attempts",5},{"down",321},{"up",45}}});FillMeasured();Lay();
  want(siteName==site && siteName.Text=="example.com" && reads("Recent measurements") && (S(state,"server")=="" || mineDown.Text=="321 Mbps"),"The results of a speed test: "+mineDown.Text);
  // Versions before 1.6.0 saved a missing speed as {}.
  Save("Benchmarks",new[]{new Map{{"time",Now},{"relay","BRU-001"},{"exit",S(state,"server","nl-ams-wg-006")},{"ms",30},{"jitter",new Map()},{"failed",0},{"attempts",5},{"down",129},{"up",new Map()}}});FillMeasured();Lay();
  foreach(var t in Under(content).OfType<TextBlock>())want(!(t.Text??"").Contains("System."),"A missing speed shows as "+t.Text);
  want(S(state,"server")=="" || mineDown.Text=="129 Mbps" && mineUp.Text=="—","A missing upload speed: "+mineDown.Text+", "+mineUp.Text);
  // One button for a new profile, with both kinds.
  foreach(var (item,privately) in new[]{("Empty profile",false),("Private profile",true)}){Fresh(1,0);want(Targets().OfType<Button>().Count(b=>Words(b).Contains("ew p"))==1,"There is more than one button for a new profile");Pick(Targets().OfType<Button>().First(b=>AutomationProperties.GetName(b)=="New profile"),item);want(editor!=null && Under(content).OfType<TextBox>().First().Text==(privately?PrivateName:""),item+" opens "+(editor==null?"nothing":"something else"));editor=null;}
  // The latency says nothing while its normal value is not known yet. The tip still explains it.
  if(scene=="connected"){Fresh(0,0);state["ready"]=false;state["samples"]=3;UpdateOverview();Lay();want(!Shows(latencyNote) && (latencyTile.ToolTip as string??"").StartsWith("Warnings start after 8 checks. 3 so far"),"While learning: "+latencyNote.Text+", "+latencyTile.ToolTip);}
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
  if(scene=="blocked"){Fresh(0,0);want(Offer!=null && !Shows(offerCard) && link.Text=="Internet blocked","The question about a program is there while the internet is blocked");state["killSwitch"]="on";state["state"]="connected";UpdateOverview();Lay();want(Shows(offerCard)==!busy,"The question does not come back");}
  // Programs: an edited rule keeps its place and stays paused. Cancel leaves nothing behind for the next one.
  string rules="[{\"app\":\"a.exe\",\"profile\":\"Work\",\"auto\":true},{\"app\":\"b.exe\",\"profile\":\"Work\",\"auto\":false},{\"app\":\"c.exe\",\"profile\":\"Travel\",\"auto\":true}]";
  if(Os.Win){
   Action begin=()=>{Fresh(AutoPage,0);Save("AppProfiles",Json.Deserialize<object>(rules));Open(AutoPage);Lay();};
   begin();hit("Turn off b.exe");want(reads("Off") && by("Turn on b.exe")!=null && !Yes(AppRules(Value("AppProfiles"))[1],"on"),"A program cannot be turned off");
   hit("Edit b.exe");want(box("Program file name").Text=="b.exe" && pick("Profile for this program").SelectedItem as string=="Work" && named("Save changes")!=null,"Edit does not fill in the program");
   box("Program file name").Text="z.exe";pick("Profile for this program").SelectedItem="Travel";press("Save changes");
   want(each("AppProfiles","app")=="a.exe z.exe c.exe" && each("AppProfiles","profile")=="Work Travel Travel" && !Yes(AppRules(Value("AppProfiles"))[1],"on"),"The programs after an edit: "+Value("AppProfiles"));
   hit("Turn on z.exe");want(Yes(AppRules(Value("AppProfiles"))[1],"on"),"A program cannot be turned on");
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
  Fresh(5,100);string from=RulesFrom();press("Change rules");Pump();Lay();want(page==1 && editor!=null && editor.Name==from,"Change rules opens "+(editor==null?"nothing":editor.Name)+", not "+from);editor=null;
  Fresh(5,100);Fake.SetValue("HKEY_CURRENT_USER\\"+HK+"\\Profiles","Travel","{\"where\":\"International\",\"relay\":{\"only\":\"NL\",\"exclude\":\"\"}}");Fake.SetValue("HKEY_CURRENT_USER\\"+HK,"LastProfile","\"Travel\"");press("Change rules");Pump();Lay();want(reads("Entry server only in (optional)"),"Change rules leaves the entry server closed");editor=null;
  Fresh(0,0);policy=Parse("{\"exclude\":\"FR\"}");UpdateOverview();Lay();if(Shows(filterRow)){press("See rules");want(page==5,"See rules opens "+Pages[page]);}else want(scene=="setup" || LastProfile()!="" || InUse()!="","The rules that still apply are not mentioned");policy=new Map();
  // The rule for names is there before saving.
  Fresh(1,1);want(reads(NameRule),"A new profile does not say which names are allowed");box("Profile name").Text="Hotel: Wi-Fi";Lay();want(Under(content).OfType<TextBlock>().First(t=>t.Text==NameRule).Foreground==B(Amber),"A name that is not allowed is not marked");editor=null;
  Fresh(1,3);want(!reads(NameRule),"A name that is fine still gets the rule");editor=null;
  // Speed: a measured exit can be connected to, by its own ID or the one in the saved list. Without either there is no button.
  Catalog();File.WriteAllText(Path.Combine(dir,"catalog","exits.json"),"{\"exits\":[{\"id\":\"mullvad-fr-par-wg-001\",\"provider_id\":\"fr-par-wg-001\"}]}");
  Action speed=()=>{Fresh(0,0);Save("Benchmarks",new[]{"nl-ams-wg-006|","ie-dub-wg-101|mullvad-ie-dub-wg-101","fr-par-wg-001|","de-fra-wg-402|"}.Select(x=>new Map{{"time",Now},{"relay","BRU-001"},{"exit",x.Split('|')[0]},{"id",x.Split('|')[1]},{"ms",30},{"failed",0},{"attempts",5}}).ToArray());Open(CheckPage);UpdatePage();Lay();};
  speed();bool on=S(state,"state")=="connected";want(string.Join(" ",speedGo.Select(g=>g.Key))==(S(state,"server")==""?"":"nl-ams-wg-006 ")+"ie-dub-wg-101 fr-par-wg-001","Exits that can be connected to: "+string.Join(" ",speedGo.Select(g=>g.Key)));
  if(on)want(!Shows(speedGo[0].Value) && Shows((Border)speedGo[0].Value.Tag) && Shows(speedGo[1].Value),"The exit in use can be connected to again");
  if(ready && !busy)foreach(var (n,id) in new[]{("Connect to Dublin","mullvad-ie-dub-wg-101"),("Connect to Paris","mullvad-fr-par-wg-001")}){speed();hit(n);var sent=File.Exists(F("request.json"))?Parse(File.ReadAllText(F("request.json"))):new Map();want(S(sent,"action")=="connectExit" && S(sent,"exit")==id,n+" asks for "+Json.Serialize(sent));}
  // Route history: cities, with the servers when pointing at them, and a title that fits the checks.
  File.WriteAllLines(F("routes.ndjson"),new[]{"BRU-001 nl-ams-wg-006","BRU-002 nl-ams-wg-006","BRU-001 ie-dub-wg-101"}.Select((x,i)=>Json.Serialize(new Map{{"ms",30+i},{"time",Now-60000+i*20000},{"entry","BE"},{"country","NL"},{"relay",x.Split(' ')[0]},{"exit",x.Split(' ')[1]}})));
  File.WriteAllText(Path.Combine(dir,"catalog","relays.json"),"[{\"id\":\"BRU-001\",\"country_code\":\"be\",\"city_code\":\"bru\"},{\"id\":\"BRU-002\",\"country_code\":\"be\",\"city_code\":\"bru\"}]");cities=null;
  Open(ActivityPage);Lay();foreach(var x in Folded())((Action)x.Tag)();Lay();var lines=reachRows.Children.OfType<Grid>().Select(g=>(TextBlock)g.Children[1]).ToList();
  want(string.Join("|",lines.Select(t=>t.Text))=="Brussels 001 → Dublin|Brussels 002 → Amsterdam|Brussels 001 → Amsterdam" && lines[0].ToolTip as string=="BRU-001 → ie-dub-wg-101","The routes: "+string.Join("|",lines.Select(t=>t.Text)));
  want(historyTitle.Text=="Latency in the last minute" && scaleTop.Text=="50 ms" && scaleHalf.Text=="25","The chart: "+historyTitle.Text+" "+scaleTop.Text+" "+scaleHalf.Text);
  Directory.Delete(Path.Combine(dir,"catalog"),true);File.Delete(F("routes.ndjson"));cities=null;relayCity.Clear();
  foreach(var (n,ago,says) in new[]{(60,1180000L,"Latency in the last 20 minutes"),(60,30000000L,"Latency in the latest 60 checks"),(1,5000L,"Latency in the last minute"),(1,9000000L,"Latency in the latest check"),(9,170000L,"Latency in the last 3 minutes")})want(HistoryTitle(n,Now-ago,Now)==says,"The title of the chart: "+HistoryTitle(n,Now-ago,Now)+", not "+says);
  foreach(var (most,top) in new[]{(31.0,50.0),(50,50),(51,100),(180,200),(500,500),(730,1000)})want(ScaleTop(most)==top,"The scale for "+most+" ms: "+ScaleTop(most));
  // Shortcuts that are not set say so.
  if(Os.Win){Fresh(6,0);Save("Hotkeys",new Map{{"connect","Ctrl+Alt+H"}});Open(6);Lay();foreach(var x in Folded())((Action)x.Tag)();Lay();want(Under(content).OfType<TextBlock>().Count(t=>Shows(t) && t.Text=="Not set")==ShortcutIds.Length-1,"Empty shortcuts do not say that they are not set");}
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
      Plain();Fresh(v[0],v[1]);var all=Targets();if(i>=all.Count)throw new Exception(where+" is not the same twice");var x=all[i];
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
  Plain();
  // The guide's own steps.
  if(scene=="tips"){Fresh(WelcomePage,0);wantKill=true;Fake.Answer=0;Begin();var names=tasks.Select(t=>t.Name).ToList();for(int i=0;i<names.Count;i++){int n=i;Report1("Guide",names[n],()=>{Fresh(WelcomePage,0);wantKill=true;Begin();var all=tasks;Around(()=>Safe(all[n].Go));},false);}}
  
  if(brief){Finish(pressed);return;}
  // What a second press reaches: the report is copied exactly as it is shown, and the whole timeline can be opened.
  Action<bool,string> want=(ok,what)=>{if(!ok)to.WriteLine("BUG\t"+scene+"\t"+what);};
  Func<string,Button> named=n=>Targets().OfType<Button>().FirstOrDefault(b=>b.Content as string==n || (b==toggle && toggleText.Text==n) || (b!=toggle && b.Classes.Contains("deck") && Under(b).OfType<TextBlock>().Any(t=>t.Text==n)));
  Action<string> press=n=>{pressed++;var it=named(n);if(it==null){want(false,"No button "+n+" on "+Pages[page]);return;}it.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Lay();};
  // A named profile on Overview: its tags open and close, and its options can be taken over, after asking when that replaces something.
  string hk="HKEY_CURRENT_USER\\"+HK,travel="{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"FR\",\"relay\":{\"only\":\"\",\"exclude\":\"FR\"},\"privacy\":true,\"test\":true,\"strict\":true,\"separate\":true,\"owned\":true}";
  Action<string> chosen=mine=>{Fresh(0,0);Fake.SetValue(hk+"\\Profiles","Travel",travel);if(mine!="")Fake.SetValue(hk+"\\Profiles",Mine,mine);Fake.SetValue(hk,"LastProfile","\"Travel\"");Open(1);EditProfile("Travel");Lay();};
  Func<string> own=()=>Fake.GetValue("HKEY_CURRENT_USER\\"+HK+"\\Profiles",Mine,"") as string;
  // The slow limit is one of three. Numbers from before show the nearest one, and stay until another is chosen.
  foreach(var (percent,extra,level) in new[]{("","",1),("50","20",1),("60","25",1),("0","5",0),("25","10",0),("100","40",2),("300","500",2),("x","9999",1)}){Fresh(6,0);if(percent!="")Fake.SetValue(hk,"SlowPercent",percent);if(extra!="")Fake.SetValue(hk,"SlowExtraMs",extra);Open(6);Lay();want(slowLevel.SelectedIndex==level && Value("SlowPercent")==percent,"The slow limit "+percent+" % and "+extra+" ms shows as "+slowLevel.SelectedIndex);}
  Fresh(6,0);state["baseline"]=30;foreach(var (level,percent,extra,above) in new[]{(2,"100","40",100),(0,"25","10",48),(1,"50","20",65)}){slowLevel.SelectedIndex=level;Pump();want(Value("SlowPercent")==percent && Value("SlowExtraMs")==extra && limitExample.Text.EndsWith("above "+above+" ms."),"The slow limit "+level+": "+Value("SlowPercent")+" "+Value("SlowExtraMs")+", "+limitExample.Text);}
  Simpler(want,press,named);
  // Speed: five results, then all.
  foreach(int n in new[]{5,6,40}){
   Fresh(0,0);Fake.SetValue("HKEY_CURRENT_USER\\"+HK,"Benchmarks",Json.Serialize(Enumerable.Range(0,n).Select(i=>new Map{{"time",Now-i*60000},{"relay","R"+i},{"exit","x"},{"ms",30},{"jitter",1},{"failed",0},{"attempts",5}}).ToArray()));Open(CheckPage);Lay();
   Func<int> lines=()=>Under(content).OfType<TextBlock>().Where(Shows).Count(t=>t.Text.EndsWith(" → x"));int few=lines();if(n>5)press("Show more");
   want(few==5 && lines()==Math.Min(n,30) && named("Show more")==null,n+" results: "+few+" and then "+lines());
  }
  // The table names cities, with a number where the list has two exits in one. The servers show when pointing at them.
  Catalog();Fresh(0,0);Fake.SetValue("HKEY_CURRENT_USER\\"+HK,"Benchmarks",Json.Serialize(new[]{"BRU-001 nl-ams-wg-006","PAR-002 nl-ams-wg-101","BRU-001 ie-dub-wg-101","XXX-001 zz-abc-wg-001"}.Select(r=>new Map{{"time",Now},{"relay",r.Split(' ')[0]},{"exit",r.Split(' ')[1]},{"ms",30},{"failed",0},{"attempts",5}}).ToArray()));Open(CheckPage);Lay();
  var named2=Under(content).OfType<TextBlock>().Where(Shows).Where(t=>t.Text.Contains(" → ") && t.ToolTip!=null).ToList();
  want(string.Join("|",named2.Select(t=>t.Text))=="Brussels → Amsterdam 006|Paris → Amsterdam 101|Brussels → Dublin|XXX-001 → zz-abc-wg-001","The cities in the speed table: "+string.Join("|",named2.Select(t=>t.Text)));
  want(named2.Count>0 && (named2[0].ToolTip as string)=="Entry server BRU-001\nExit nl-ams-wg-006","The servers behind the cities");
  Directory.Delete(Path.Combine(dir,"catalog"),true);cities=null;relayCity.Clear();
  Fresh(6,0);want(Shows(versionText) && versionText.Text==("Hopscura "+System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3)),"The version is not in the settings");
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
   want(glance(r=>{},"on")=="4 of 4 passed","All checks passed: "+checkText.Text);want(glance(r=>{},"off")=="3 of 4 passed","Without the kill switch: "+checkText.Text);
   want(glance(r=>r["ipv6"]="leak","on")=="1 to look at","With an IPv6 leak: "+checkText.Text);want(glance(r=>{r["dnsOk"]=false;r["mullvad"]=false;},"on")=="2 to look at","With two problems: "+checkText.Text);
   foreach(var (k,v) in new (string,object)[]{("server","ie-dub-wg-101"),("dns","quad9"),("time",Now-90000000L),("dns","")})want(glance(r=>r[k]=v,"on")==CheckNow,"An old check still counts, by its "+k+": "+checkText.Text);
   KeepPrivacy(new Map{{"time",Now},{"exit","mullvad-nl-ams-wg-006"},{"mullvad",true},{"dnsOk",true},{"checked",2},{"ipv6","vpn"}});state["killSwitch"]="on";UpdateOverview();want(checkText.Text=="4 of 4 passed","A check that has just ended: "+checkText.Text);
   foreach(var (rules,says) in new[]{("{}","Any country"),("{\"only\":\"CZ,PL\",\"exclude\":\"CH\",\"strict\":true}","In 2 countries"),("{\"exclude\":\"FR\"}","Not in France"),("{\"only\":\"BE,CZ,PL\"}","In 3 countries"),("{\"relay\":\"BRU-001\",\"only\":\"BE\"}","BRU-001"),("{\"only\":\"BE\"}","In Belgium")})want(RulesText(Parse(rules))==says,"The entry rules "+rules+": "+RulesText(Parse(rules)));
   want(RulesTip(Parse("{\"only\":\"CZ,PL\",\"exclude\":\"CH\",\"strict\":true}")).StartsWith("Entry server only in Czechia or Poland. Strict mode is on."),"The whole entry rules");
  }
  // The kill switch can be turned on where it says it is off.
  if(scene=="connected"){
   Fresh(0,0);state["killSwitch"]="off";Save("KillTip",1);UpdateOverview();Lay();want(ReferenceEquals(killStatus.Foreground,B(Amber)),"A kill switch that is off is not amber");
   if(Os.Win){want(Shows(killFlip) && killFlip.IsEnabled && killFlip.IsChecked==false,"The kill switch cannot be turned on from Overview");
    Fake.Answer=0;pressed++;killFlip.IsChecked=true;Pump();var turned=File.Exists(F("request.json"))?Parse(File.ReadAllText(F("request.json"))):new Map();want(S(turned,"action")=="killswitch" && S(turned,"mode")=="on","The switch on Overview asks for "+Json.Serialize(turned));
    Fresh(0,0);state["killSwitch"]="off";UpdateOverview();Fake.Answer=-1;killFlip.IsChecked=true;Pump();want(killFlip.IsChecked==false && !File.Exists(F("request.json")),"The switch stays on after No");
    Fresh(0,0);state["killSwitch"]="on";UpdateOverview();killFlip.IsChecked=false;Pump();turned=File.Exists(F("request.json"))?Parse(File.ReadAllText(F("request.json"))):new Map();want(S(turned,"action")=="killswitch" && S(turned,"mode")=="off","Turning it off asks for "+Json.Serialize(turned));Fresh(0,0);}
   state["killSwitch"]="on";UpdateOverview();Lay();want((!Os.Win || killFlip.IsChecked==true) && !ReferenceEquals(killStatus.Foreground,B(Amber)),"A kill switch that is on still asks for something");
   Fresh(DnsPage,0);want(!dnsApply.IsEnabled,"Apply is offered for the DNS provider in use");
   want(Shows(dnsSpeed) && dnsSpeed.IsEnabled,"The DNS speed test is not on DNS");
  }
  if(Os.Win && scene=="connected")Place(want);
  Honest(want);
  Eight(want,press,named);Clearer(want,press,named);Newest(want,press,named);Ten(want,press,named);Hunt(want,press);Glance(want);Latest(want,press,named);if(scene!="tips" && scene!="hosts")Layout15(want,press);
  // On or off, in words, in colour and on the button, on every page.
  {Fresh(0,0);string head=scene=="blocked"?"Internet blocked":scene=="disconnected"?"VPN is off":scene=="setup"?"Not set up yet":scene=="busy"?"Finding an exit…":"VPN is on",does=scene=="disconnected"?"Connect":scene=="setup"?"Set up helper":scene=="busy"?"Cancel":"Disconnect";
   want(link.Text==head,"The panel says "+link.Text+", not "+head);want(toggleText.Text==does && AutomationProperties.GetName(toggle)==does,"The large button says "+toggleText.Text+" and is called "+AutomationProperties.GetName(toggle)+", not "+does);
   want(ReferenceEquals(link.Foreground,B(scene=="blocked"?Amber:scene=="disconnected"?Muted:"#FFF4D9")),"The colour of the state does not fit "+head);want(ReferenceEquals(toggle.Background,B(does=="Connect" || does=="Set up helper"?"#FF6A33":White)),"The colour of the large button does not fit "+does);
   want(toggle.Bounds.Width>=180 && toggle.Bounds.Height==PanelHeight,"The large button is "+toggle.Bounds);want(connectionDetail.Text==(scene=="connected"?"Travel profile":scene=="disconnected"?"Connect uses My settings":connectionDetail.Text),"Under the state it says "+connectionDetail.Text);want(NextText(Parse("{\"test\":true}")).Contains("a few minutes"),"Testing first is not mentioned");if(scene=="connected" || scene=="disconnected")want(hero.Bounds.Height<=92,"The large keys take too much room: "+hero.Bounds.Height);want(!Shows(barGo),"The bar has a second button on Overview");
   if(scene=="disconnected")want(relay.Text=="Fastest" && exit.Text=="Fastest" && Choices(cityA).StartsWith("Entry server|In any country|Edit ") && Choices(cityB).StartsWith("Exit server|Outside my country|Choose a city or server…|Edit "),"What Connect will use: "+relay.Text+" "+Choices(cityA)+", "+exit.Text+" "+Choices(cityB));
   foreach(int p in NavOrder.Where(p=>p!=0)){Fresh(p,0);want(Shows(barGo)==ready,"The bar on "+Pages[p]+(ready?" has no button":" has a button before setup"));
    if(ready){want(barTitle.Text==(head=="VPN is on"?"VPN is on  ·  Amsterdam":head),"The bar on "+Pages[p]+" says "+barTitle.Text);want(barText.Text==does,"The button in the bar on "+Pages[p]+" says "+barText.Text);}}
   Fresh(WelcomePage,0);want(!Shows(barGo),"The welcome guide has the bar");}
  foreach(var (rules2,says3) in new[]{("{\"where\":\"Abroad\"}","Fastest|Outside my country|Fastest|Outside my country"),("{\"where\":\"Local\"}","Fastest|In any country|Fastest|In my country"),("{\"where\":\"Countries\",\"countries\":\"NL\",\"relay\":{\"id\":\"BRU-001\"}}","BRU-001|Your choice|Fastest|In Netherlands"),("{\"where\":\"Exclude\",\"exclude\":\"FR\",\"relay\":{\"exclude\":\"FR\"}}","Fastest|Not in France|Fastest|Not in France")})want(string.Join("|",Planned(Parse(rules2)))==says3,"What "+rules2+" will use: "+string.Join("|",Planned(Parse(rules2))));
  // Profiles on Overview. Every profile can be connected to, except the one in use, whose light is on. The one that Connect uses is marked while off.
  if(scene=="connected" || scene=="disconnected"){
   Func<string,Button> to4=n=>Under(placeList).OfType<Button>().First(b=>AutomationProperties.GetName(b)=="Connect with "+n);
   Fresh(0,0);want(placeList.Children.Count==3,"The profiles on Overview: "+placeList.Children.Count);
   if(scene=="connected"){var used=Under(placeList).OfType<Button>().Where(b=>b.Classes.Contains("deck") && ReferenceEquals(b.Background,B("#2C1A12"))).ToList();want(!Under(placeList).OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="Connect with Travel") && used.Count==1 && AutomationProperties.GetName(used[0])=="Travel, in use" && Under(placeList.Children[0]).Contains(used[0]) && used[0].IsEnabled && to4("Work").IsEnabled,"The profile in use is not marked");}
   else{Fake.SetValue("HKEY_CURRENT_USER\\"+HK,"LastProfile","\"Work\"");UpdateOverview();Lay();want(connectionDetail.Text=="Connect uses Work" && Under(placeList.Children[0]).OfType<TextBlock>().Any(x=>x.Text=="Work"),"The chosen profile is not on top, or not named: "+connectionDetail.Text);}
   Fresh(0,0);pressed++;to4("Work").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();var asked=File.Exists(F("request.json"))?Parse(File.ReadAllText(F("request.json"))):new Map();want(S(asked,"profile")=="Work" && LastProfile()=="Work","Overview asks for "+Json.Serialize(asked));
   Fresh(DnsPage,0);pressed++;barGo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Lay();asked=File.Exists(F("request.json"))?Parse(File.ReadAllText(F("request.json"))):new Map();want(S(asked,"action")==(scene=="connected"?"disconnect":"connect"),"The bar asks for "+Json.Serialize(asked));want(barTitle.Text==(scene=="connected"?"Disconnecting…":"Finding an exit…"),"After pressing it the bar says "+barTitle.Text);
  }
  // What the bar at the bottom says is next.
  {var at=new DateTime(2026,3,2,8,0,0);Func<DateTime,long> ms=t=>new DateTimeOffset(t).ToUnixTimeMilliseconds();var list2=SchedulesIn("[{\"id\":\"a1\",\"time\":\"09:00\",\"days\":\"1111111\",\"kind\":\"connect\",\"profile\":\"Work\",\"on\":true}]");var no=new List<Map>();
   foreach(var (list3,rotate,says2) in new[]{(list2,0L,"Connects at 09:00 with Work"),(list2,ms(at.AddMinutes(30)),"Changes exit after 08:30"),(list2,ms(at.AddHours(2)),"Connects at 09:00 with Work"),(no,ms(at.AddMinutes(-5)),"Changes exit when quiet"),(no,0L,"")})want(NextUp(list3,rotate,at)==says2,"Next: "+NextUp(list3,rotate,at)+", not "+says2);}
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
   Fresh(0,0);var ask1=(Button)checkTile.Children[0];want(checkText.Text==CheckNow,"The check is not offered: "+checkText.Text);pressed++;ask1.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Lay();
   want(page==CheckPage && File.Exists(F("request.json")) && S(Parse(File.ReadAllText(F("request.json"))),"action")=="privacy","Check now does not check");
   Fresh(1,0);want(Targets().OfType<Button>().Count(b=>b.Content as string=="Reconnect")==(InUse()==""?0:1),"The active profile does not say Reconnect");
  }
  // A favourite that was removed can be put back in its place, until the list changes or the page is left.
  string hkcu="HKEY_CURRENT_USER\\"+HK;Func<string> kept4=()=>string.Join(" ",Favourites().Select(f=>S(f,"server")));
  Func<string,string> fav=c=>"{\"id\":\"mullvad-"+c+"\",\"server\":\""+c+"\",\"city\":\""+c+"\",\"country\":\"IE\"}";
  Action<int> three=n=>{Fresh(0,0);Fake.SetValue(hkcu,"Favourites","["+string.Join(",",new[]{"aaa","bbb","ccc"}.Take(n).Select(fav))+"]");Open(0);Lay();};
  Action<string> drop1=n=>{pressed++;Pick(Under(favouriteList).OfType<Button>().First(b=>(AutomationProperties.GetName(b)??"")=="More for "+n),"Remove from favourites");};
  foreach(string n in new[]{"aaa","bbb","ccc"}){three(3);press("Show all 3");drop1(n);want(!kept4().Contains(n) && named("Undo")!=null,"Removing "+n+": "+kept4());UpdateFavourites();Lay();want(named("Undo")!=null,"Undo goes away by itself");press("Undo");want(kept4()=="aaa bbb ccc" && named("Undo")==null,"Putting "+n+" back: "+kept4());}
  three(3);press("Show all 3");drop1("aaa");drop1("bbb");press("Undo");want(kept4()=="bbb ccc","Only the last one comes back: "+kept4());
  three(1);drop1("aaa");want(kept4()=="" && named("Undo")!=null,"Removing the only one");press("Undo");want(kept4()=="aaa","Putting the only one back: "+kept4());
  three(3);press("Show all 3");drop1("bbb");Open(1);Open(0);Lay();want(named("Undo")==null && kept4()=="aaa ccc","Undo stays after leaving the page");
  if(scene=="connected"){
   three(3);press("Show all 3");drop1("bbb");pressed++;Pick(addFavourite,"This server");want(named("Undo")==null && kept4()=="aaa ccc nl-ams-wg-006","Undo after adding another: "+kept4());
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
   if(Os.Win){Fresh(5,0);want(says("With the kill switch off, they always work")==(killBox.IsChecked!=true) && killLan.IsEnabled==(killBox.IsChecked!=true || (ready && !busy)),"The choice under the kill switch, which is "+(killBox.IsChecked==true?"on":"off"));}
   want(KillHint(false).StartsWith("With the kill switch off") && KillHint(true).StartsWith("Turn this off"),"When it says to turn the kill switch on");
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
   Fresh(0,0);want(link.Text=="Not set up yet" && toggleText.Text=="Set up helper" && Shows(setupCard),"Setting up: "+link.Text);
   Directory.CreateDirectory(Path.GetDirectoryName(installed));File.WriteAllText(installed,"old");
   try{
    Fresh(0,0);want(link.Text=="Helper update needed" && toggleText.Text=="Update helper" && toggle.IsEnabled && !Shows(setupCard) && TrayStatus()=="Update helper","Updating: "+link.Text+", "+toggle.Content+", "+TrayStatus());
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
   // Spaces in a name. The name of My settings is taken, however it is written.
   start();rename("Travel","Max Privacy",-1);want(Names().Contains("Max Privacy") && !Names().Contains("Travel") && LastProfile()=="Max Privacy" && olds()=="Travel>Max Privacy" && uses()=="Work Max Privacy Max Privacy Max Privacy  -" && Called("travel")=="Max Privacy","A name with a space: "+string.Join("|",Names())+" "+uses()+" "+olds());
   start();foreach(string taken in new[]{"My settings","my SETTINGS","My-settings"}){rename("Travel",taken,-1);want(Names().Contains("Travel") && notice.Text.Contains("taken by My settings"),"Two profiles are called My settings: "+notice.Text);editor=null;}
   // Capitals: Windows finds a profile whatever they are, so the app has to as well.
   start();rename("Travel","work",0);want(string.Join(" ",Names())=="work" && LastProfile()=="work" && uses()=="Work work work work  -","The name of another profile in other capitals: "+string.Join(" ",Names())+" last "+LastProfile()+" "+uses());
   start();rename("","TRAVEL",0);want(string.Join(" ",Names())=="TRAVEL Work" && LastProfile()=="TRAVEL","A new profile over one in other capitals: "+string.Join(" ",Names())+" last "+LastProfile());
   start();Fake.SetValue(hk,"LastProfile","\"travel\"");want(LastProfile()=="Travel" && Called("travel")=="Travel","The last profile in other capitals: "+LastProfile());
   // The profile goes away while its form is open.
   start();EditProfile("Travel");Lay();Under(content).OfType<TextBox>().First().Text="Trip";Lay();new FakeKey(root).DeleteValue("Travel");press("Save profile");
   want(string.Join(" ",Names())=="Trip Work" && uses()=="Work Trip Trip Trip  -","Renaming one that is gone: "+string.Join(" ",Names())+" "+uses()+" "+notice.Text);editor=null;
   // Made with the terminal under an old name, then deleted here. The old name is not brought back to life.
   start();rename("Travel","Trip",-1);Fake.SetValue(root,"Travel",travel);EditProfile("Travel");Lay();Fake.Answer=0;press("Delete profile");Fake.Answer=-1;want(olds()=="","Deleting a profile leaves its name for another: "+olds());editor=null;
   foreach(string wrong in new[]{"no: good","two  spaces","../away"}){start();rename("Travel",wrong,-1);want(string.Join(" ",Names())=="Travel Work" && editor!=null,"A name that is not allowed: "+wrong);editor=null;}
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
   Func<List<string>> words=()=>Under(content).OfType<TextBlock>().Where(Shows).Select(t=>t.Text).ToList();
   chosen("");editor=null;Open(1);Lay();want(words().Any(w=>w.Contains("Avoids France")) && words().Any(w=>w.Contains("Mullvad-owned") && w.Contains("trict mode")),"The card of a profile does not say everything: "+string.Join(" | ",words()));
   chosen("");Fake.Answer=-1;press("Use as My settings");want(own()==travel && LastProfile()==Mine && !Fake.Log.Any(l=>l.StartsWith("ask ")),"Taking over a profile");editor=null;
   string kept=travel.Replace("FR","DE");chosen(kept);press("Use as My settings");want(own()==kept && LastProfile()=="Travel" && Fake.Log.Any(l=>l.StartsWith("ask ")),"Saying no to replacing My settings");
   Fake.Answer=0;press("Use as My settings");want(own()==travel,"Saying yes to it");Fake.Answer=-1;editor=null;
  }
  Fresh(BackupPage,0);want(named("Copy")==null && named("Hide")==null,"Copying before the report is shown");press("Show diagnostics");
  var report=Under(content).OfType<TextBox>().First(Shows);string shown=report.Text;
  want(shown.StartsWith("Hopscura ") && shown.Contains("Kill switch: ") && report.IsReadOnly,"The report is not shown");
  state["health"]="slow";press("Copy");want(Fake.Clipped==shown,"What was copied is not what was shown");
  press("Hide");want(!Under(content).OfType<TextBox>().Any(Shows) && named("Show diagnostics")!=null,"Hiding the report");
  foreach(var c in new[]{new[]{8,0},new[]{9,1},new[]{48,1},new[]{100,3}}){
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
   foreach(var x in new[]{"disconnect|disconnected|Disconnecting…|VPN is off","connect|connected|Connecting…|Connected to Oslo","connect|error|Stopping…|"}){
    var p=x.Split('|');Fresh(0,0);busy=true;lastAction=p[0];runNow=new Map();stageNow=new Map{{"stage",p[1]},{"time",Now},{"city","Oslo"}};disconnecting=EndsOff();UpdateOverview();
    want(link.Text==p[2] && jobText.Text==p[3],"When "+p[1]+" the banner says "+link.Text+" "+jobText.Text);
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
  want(go(0,Key.D2,ModifierKeys.Control)==1 && go(0,Key.D3,ModifierKeys.Control)==5 && go(0,Key.D4,ModifierKeys.Control)==ActivityPage && go(0,Key.D5,ModifierKeys.Control)==6 && go(6,Key.NumPad1,ModifierKeys.Control)==0,"Ctrl and a number opens page "+page);
  want(go(0,Key.D6,ModifierKeys.Control)==0 && go(0,Key.D2,ModifierKeys.None)==0 && go(0,Key.D2,ModifierKeys.Control|ModifierKeys.Alt)==0,"Another key opens page "+page);
  want(go(AutoPage,Key.Tab,ModifierKeys.Control)==2 && go(2,Key.Tab,ModifierKeys.Control)==1 && go(5,Key.Tab,ModifierKeys.Control)==DnsPage && go(CheckPage,Key.Tab,ModifierKeys.Control)==ActivityPage && go(ActivityPage,Key.Tab,ModifierKeys.Control)==CheckPage && go(1,Key.Tab,ModifierKeys.Control)==AutoPage && go(0,Key.Tab,ModifierKeys.Control)==0 && go(1,Key.Tab,ModifierKeys.None)==1,"Ctrl+Tab opens page "+page);
  Fresh(1,3);OnKey(Key.Escape,ModifierKeys.None,false);want(editor==null && page==1 && Targets().OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="New profile"),"Esc does not leave the form");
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
 internal int Pressed(string which){try{if(which.StartsWith("pictures="))return Pictures(which.Substring(9));if(which.Contains("-views="))return Viewed(which.Split('-')[0],which.Split(new[]{'='},2)[1]);if(which.StartsWith("reach="))return Reached(which.Substring(6));if(which.StartsWith("frame="))return Framed(which.Substring(6));if(which.StartsWith("docs="))return ForDocs(which.Substring(5));PressAll(which);return 0;}catch(Exception e){Console.WriteLine(e);return 1;}}
 // Six things that 1.8.0 made clearer.
 void Clearer(Action<bool,string> want,Action<string> press,Func<string,Button> named){
  Func<string,TextBlock> text=s=>Under(Find<Grid>("Root")).OfType<TextBlock>().FirstOrDefault(t=>Shows(t) && (t.Text??"")==s);
  // The guide offers notifications. They are on there unless turned off before, and saved when it sets things up.
  const string tell="Tell me when the VPN drops";Func<CheckBox> tells=()=>Under(content).OfType<CheckBox>().FirstOrDefault(c=>tell.Equals(c.Content) && Shows(c));int asks=Os.Win?3:4;
  foreach(string had in new[]{"","0","1"}){
   Fresh(WelcomePage,0);Fake.SetValue("HKEY_CURRENT_USER\\"+HK,"Notifications",had);Open(WelcomePage);step=asks;Open(WelcomePage);Lay();
   want(tells()!=null && tells().IsChecked==(had!="0") && Value("Notifications")==had,"The guide with notifications '"+had+"': "+(tells()==null?"does not ask":tells().IsChecked+", saved "+Value("Notifications")));if(tells()==null)break;
   if(had==""){tells().IsChecked=false;Pump();want(Value("Notifications")=="0","Turning notifications off in the guide is not saved");tells().IsChecked=true;Pump();want(Value("Notifications")=="1","Turning notifications on in the guide is not saved");}
  }
  if(scene=="connected" || scene=="disconnected")foreach(bool on in new[]{true,false}){Fresh(WelcomePage,0);Fake.SetValue("HKEY_CURRENT_USER\\"+HK,"Notifications",on?"":"0");Open(WelcomePage);Fake.Answer=0;Begin();Fake.Answer=-1;want(Value("Notifications")==(on?"1":"0"),"After the guide, notifications are '"+Value("Notifications")+"'");tasks=null;}
  // What is folded does not sound as if every server is blocked.
  Fresh(5,0);want(text("Allowed entry servers")!=null && text("Blocked entry servers")==null,"The name of the entry server rules");
  // A trusted network says so beside its name, and linking a profile is not the main thing to do there. It follows the network.
  Fresh(2,0);foreach(var (network,safe) in new[]{("Home",true),("Cafe",false),("",false),("Home",true)}){
   state["network"]=network;UpdatePage();Lay();var link1=named("Link profile")??Under(content).OfType<Button>().First(b=>b.Content as string=="Link profile");var mark=text("Trusted");
   want((mark!=null)==safe && ReferenceEquals(link1.Background,B("#FF6A33"))==!safe && (named("Trust this network")!=null)==(network=="Cafe"),"On network '"+network+"': "+(mark==null?"not called trusted":"called trusted")+", the link button is "+link1.Background);
   if(safe && mark!=null)want(Math.Abs(mark.TranslatePoint(new Point(0,mark.Bounds.Height/2),content).Y-networkLabel.TranslatePoint(new Point(0,networkLabel.Bounds.Height/2),content).Y)<6,"Trusted is not beside the name");
  }
  // "Rules" are those for entry servers.
  Fresh(AutoPage,0);want(Under(Find<StackPanel>("Tabs")).OfType<TextBlock>().Any(t=>t.Text=="Programs and times") && Everything().Any(h=>h.Title=="Programs and times") && !Everything().Any(h=>h.Title=="Rules"),"The tab for programs and schedules");
  // The names of both cities in full, also with the largest text in a window of 1280 by 840.
  if(scene=="connected"){
   var root=Find<Grid>("Root");Fresh(0,0);
   foreach(var (from,to1) in new[]{("Brussels","Amsterdam"),("Salt Lake City","San Francisco")})foreach(double w in new[]{1280/1.5,920,1070,1700}){
    state["relayCity"]=from;state["city"]=to1;UpdateOverview();for(int i=0;i<4;i++){foreach(var c in Under(root))c.InvalidateMeasure();root.InvalidateMeasure();root.Measure(new Size(w,760));root.Arrange(new Rect(0,0,w,760));root.UpdateLayout();}
    foreach(var t in new[]{relay,exit}){var full=new TextBlock{Text=t.Text,FontFamily=t.FontFamily,FontSize=t.FontSize,FontWeight=t.FontWeight};full.Measure(Size.Infinity);want(t.Bounds.Width>=full.DesiredSize.Width-.5,"At "+Math.Round(w)+" "+t.Text+" is cut short: "+t.Bounds.Width+" of "+full.DesiredSize.Width);}
    Func<Control,Rect> at=c=>new Rect(c.TranslatePoint(new Point(0,0),hero),c.Bounds.Size);
    want(hero.Bounds.Height==PanelHeight && at(cityA).Top>=0 && at(cityB).Bottom<=PanelHeight && !at(cityA).Intersects(at(cityB)) && at(cityA).Left>=-1 && at(cityB).Right<=at(Shows(pauseGo)?pauseGo:toggle).Left+1,"At "+Math.Round(w)+" the cities "+at(cityA)+" and "+at(cityB)+" do not fit in the panel");
    want(at(cityA).Width>150 && Math.Abs(at(cityA).Width-at(cityB).Width)<1 && at(toggle).Right<=hero.Bounds.Width+1,"At "+Math.Round(w)+" the large keys are "+at(cityA)+", "+at(cityB)+" and "+at(toggle));
    // Every name can be read in full.
    foreach(var t in new Panel[]{placeList,favouriteList}.SelectMany(l=>Under(l).OfType<TextBlock>()).Where(t=>t.FontSize==KeyFont)){var full=new TextBlock{Text=t.Text,FontFamily=t.FontFamily,FontSize=t.FontSize,FontWeight=t.FontWeight};full.Measure(Size.Infinity);want(t.Bounds.Width>=full.DesiredSize.Width-.5,"At "+Math.Round(w)+" the key "+t.Text+" is cut short: "+t.Bounds.Width+" of "+full.DesiredSize.Width);}
    // Every key in a list is as wide as the others, and ends where the large keys do.
    foreach(var list in new Panel[]{placeList,favouriteList})want(list.Children.OfType<Control>().Select(c=>Math.Round(c.Bounds.Width)).Distinct().Count()==1,"At "+Math.Round(w)+" the keys are not equally wide: "+string.Join(" ",list.Children.Select(c=>c.Bounds.Width)));
   }
  }
  // SLOW is a word on a Stream Deck key.
  Fresh(6,0);want(limitExample.Text.Contains("you get a warning above ") && !limitExample.Text.Contains("SLOW"),"The slow limit says: "+limitExample.Text);
 }
 // The Overview of 1.7.0: one row of figures, nothing that jumps, no old servers while choosing, short lists and one name for each thing.
 // Where things are, and that no room is wasted: the fifteen changes to the layout in 1.7.0.
 void Layout15(Action<bool,string> want,Action<string> press){
  string hk="HKEY_CURRENT_USER\\"+HK;var root=Find<Grid>("Root");
  Action<double> wide=w=>{for(int i=0;i<2;i++){foreach(var c in Under(root))c.InvalidateMeasure();root.InvalidateMeasure();root.Measure(new Size(w,2600));root.Arrange(new Rect(0,0,w,2600));}};
  Func<Control,Point> at=c=>c.TranslatePoint(new Point(0,0),root);Func<Control,double> end=c=>at(c).X+c.Bounds.Width;
  Func<string,TextBlock> text=s=>Under(root).OfType<TextBlock>().FirstOrDefault(t=>Shows(t) && t.Text==s);
  // The line at the bottom has the figures on Overview, and the state with its button on every other page. The tabs are beside the title.
  foreach(int p in NavOrder){
   Fresh(p,0);want(Shows(bar)==(p!=0) && (p==0 || Shows(notice)),"The bar or its words on "+Pages[p]);if(p!=0 && ready)want(footer.Bounds.Height<=62,"The bar on "+Pages[p]+" is "+footer.Bounds.Height+" high");
   var title=Find<TextBlock>("TitleText");foreach(Button b in Find<StackPanel>("Tabs").Children)want(Shows(b) && at(b).X>end(title) && Math.Abs(at(b).Y+b.Bounds.Height/2-at(title).Y-title.Bounds.Height/2)<8,"The tab "+Words(b)+" is not beside the title");
   want(at(content).Y<=(p==0?64:140),"The page "+Pages[p]+" starts at "+at(content).Y);
   foreach(double w in new[]{853.0,920,1070,1900}){wide(w);var off=Targets().Where(c=>end(c)>w+1).Select(Words).ToList();want(off.Count==0,"At "+w+" on "+Pages[p]+" beyond the edge: "+string.Join(", ",off));}
   wide(1070);foreach(var pick in Under(content).OfType<ComboBox>().Where(Shows))foreach(var words in Under(pick).OfType<TextBlock>().Where(x=>Shows(x) && (x.Text??"")!=""))want(words.Bounds.Height<words.FontSize*1.9,"A choice takes two lines on "+Pages[p]+": "+words.Text);wide(1900);
   want(content.Bounds.Width>1300,"A wide window is not used on "+Pages[p]+": "+content.Bounds.Width);
  }
  if(scene=="connected" || scene=="disconnected"){
   // The state is over the map. Under it the route and the button, from edge to edge.
   Fresh(0,0);want(hero.Bounds.Height==PanelHeight && Math.Abs(end(toggle)-end(hero))<2 && Math.Abs(at(cityA).X-at(hero).X)<1 && Math.Abs(at(link).X-at(hero).X)<2,"The large keys: "+hero.Bounds+", the button ends at "+end(toggle));
   want(end(cityA)<at(cityB).X && end(cityB)<at(toggle).X && at(hero).Y>at(link).Y && at(placeList).Y>at(hero).Y,"The route is not before the button, or the order is wrong");
   // The map is as wide as the window, and has what the keys leave of its height. While off it has the last route.
   Catalog();File.WriteAllText(F("routes.ndjson"),"{\"ms\":30,\"time\":"+Now+",\"entry\":\"BE\",\"country\":\"NL\",\"relay\":\"BRU-001\",\"exit\":\"nl-ams-wg-006\"}\n");Open(0);UpdatePage();Lay();
   Func<string> lastEvent=()=>string.Join(" ",Under(recentRows.Children[0]).OfType<TextBlock>().Select(x=>x.Text));Action<string> filled=null;Action<double,double> sized=(w,h)=>{for(int i=0;i<3;i++){foreach(var c in Under(root))c.InvalidateMeasure();root.InvalidateMeasure();root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));FillMap();}};
   Action<string> fills=when=>{sized(1070,760);filled(when);};
   filled=when=>{var sv=Find<ScrollViewer>("Scroll");double left=sv.Viewport.Height-content.Bounds.Height;want(Shows(mapCard) && !Shows(recent) && mapCard.Bounds.Width>root.Bounds.Width-2 && at(mapCard).Y+mapCard.Bounds.Height<=at(hero).Y && (Math.Abs(left)<2 && sv.Extent.Height<=sv.Viewport.Height+.5 || left<0 && mapCard.Bounds.Height==LeastMap),when+" the map does not fill what is left: "+Shows(mapCard)+" "+Shows(recent)+" "+mapCard.Bounds+", "+left+" left");};
   foreach(var c in new[]{portCard,killTip,hostTip,offerCard})c.Visibility=Visibility.Collapsed;fills("At first");double high1=mapCard.Bounds.Height;want(high1>340,"The map is only "+high1+" high");
   foreach(var (w,h) in new[]{(920.0,720.0),(1070,772),(1280,840),(1700,950),(1070,1300)}){sized(w,h);filled("At "+w+" by "+h);}sized(1070,760);
   want(Shows(mapSays)==(scene=="disconnected"),"The map does not say whether it is the last route");
   foreach(var c in new[]{portCard,killTip,hostTip,offerCard})c.Visibility=Visibility.Collapsed;sized(920,720);{var sv=Find<ScrollViewer>("Scroll");want(sv.Extent.Height<=sv.Viewport.Height+.5,"Overview does not fit in the smallest window without scrolling: "+sv.Extent.Height+" in "+sv.Viewport.Height);}
   Save("Favourites",new[]{"aaa","bbb","ccc","ddd"}.Select(x=>new Map{{"id","mullvad-"+x},{"server",x},{"city",x},{"country","NL"}}).ToArray());UpdateOverview();foreach(var c in new[]{portCard,killTip,hostTip,offerCard})c.Visibility=Visibility.Collapsed;fills("With four favourites");
   Save("Favourites",new Map[0]);UpdateOverview();foreach(var c in new[]{portCard,killTip,hostTip,offerCard})c.Visibility=Visibility.Collapsed;fills("Without favourites");
   // Without the map, the last events take its place. Without a timeline either, nothing does.
   File.WriteAllLines(EventFile,Enumerable.Range(0,9).Select(i=>Json.Serialize(new Map{{"k",i==8?"drop":"connected"},{"t",Now-(9-i)*1000},{"why","app"},{"server","nl-ams-wg-006"},{"city","Amsterdam"}})));
   Save("RouteMap",0);Open(0);UpdatePage();Lay();want(map==null && Shows(recent) && recentRows.Children.Count==FewEvents && lastEvent().Contains("The VPN dropped"),"Without the map: "+Shows(recent)+" "+recentRows.Children.Count+" "+(recentRows.Children.Count>0?lastEvent():""));
   File.AppendAllText(EventFile,Json.Serialize(new Map{{"k","back"},{"t",Now},{"server","nl-ams-wg-006"},{"city","Oslo"}})+"\n");File.SetLastWriteTimeUtc(EventFile,DateTime.UtcNow.AddSeconds(3));UpdatePage();Lay();want(lastEvent().Contains("Oslo") && recentRows.Children.Count==FewEvents,"A new event does not appear: "+lastEvent());
   press("Timeline");want(page==ActivityPage,"Timeline opens "+Pages[page]);
   Save("Timeline",0);Open(0);UpdatePage();Lay();want(!Shows(recent),"The events are shown with the timeline off");
   Save("Timeline",1);File.Delete(EventFile);Save("RouteMap",1);Open(0);UpdatePage();Lay();want(Shows(mapCard) && !Shows(recent),"The map does not come back");
  }
  // Two columns, and one where they would be narrow.
  Action<string,Func<Cells>,int> two=(name,find,least)=>{wide(1070);var c=find();var xs=c==null?new double[0]:c.Children.OfType<Control>().Where(Shows).Select(k=>k.Bounds.X).ToArray();want(xs.Length>=least && xs.Distinct().Count()==2,name+" is not in two columns: "+string.Join(" ",xs));
   if(c==null)return;wide(920);want(c.Children.OfType<Control>().Where(Shows).All(k=>k.Bounds.Width>=c.Least),name+" has narrow columns in the smallest window");wide(720);want(c.Children.OfType<Control>().Where(Shows).Select(k=>k.Bounds.X).Distinct().Count()==1,name+" is not in one column with large text on a small screen");};
  Func<Cells> first=()=>Under(content).OfType<Cells>().FirstOrDefault(c=>c.Least>0);
  Fresh(6,0);two("Settings",first,2);foreach(string s in new[]{"Start with Windows","Connect when Hopscura starts","Close to tray","Show notifications","Check for updates","Keep a timeline","Show the route map"})want(!Os.Win || Under(content).OfType<CheckBox>().Any(c=>s.Equals(c.Content) && Shows(c)),"The setting is gone: "+s);
  Fresh(CheckPage,0);want(Math.Abs(at(runSpeed).Y+runSpeed.Bounds.Height/2-at(mineMs).Y)<30 && at(mineMs).X<at(runSpeed).X,"The results are not beside Test speed");
  Fresh(1,0);two("Profiles",first,3);
  Fresh(CheckPage,0);Fake.SetValue(hk,"PrivacyReport",Json.Serialize(new Map{{"time",Now},{"server","nl-ams-wg-006"},{"dns",S(Dns,"provider")},{"mullvad",true},{"dnsOk",true},{"checked",2},{"ipv6","none"}}));busy=false;FillPrivacy();two("Privacy check",first,3);
  Fresh(1,3);two("The form of a profile",first,4);var form=first();wide(1070);var head=Under(form).OfType<Button>().First(b=>AutomationProperties.GetName(b)=="Exit servers");head.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));wide(1070);
  var open=form.Children.OfType<Control>().First(c=>Under(c).Contains(head));want(open.Bounds.Width==form.Bounds.Width && form.Children.OfType<Control>().Where(c=>c!=open).All(c=>c.Bounds.Width<form.Bounds.Width/2+1 && (c.Bounds.Bottom<=open.Bounds.Y+1 || c.Bounds.Y>=open.Bounds.Bottom-1)),"An open section is not on a row of its own: "+string.Join(" | ",form.Children.Select(c=>c.Bounds)));editor=null;
  // The buttons that add something are beside their heading, and the form opens under it.
  foreach(var x in new[]{"Add program|Profile for a program","Add to schedule|Schedule"}){Fresh(AutoPage,0);string name=x.Split('|')[0];var b=Under(content).OfType<Button>().First(c=>name.Equals(c.Content));want(Math.Abs(at(b).Y+b.Bounds.Height/2-at(text(x.Split('|')[1])).Y-10)<10,name+" is not beside its heading");double y=at(b).Y;press(name);Lay();var save=Under(content).OfType<Button>().First(c=>Shows(c) && (name=="Add program"?"Save program":"Save schedule").Equals(c.Content));want(!Shows(b) && at(save).Y-y<320,"The form of "+name+" opens far away: "+(at(save).Y-y));}
  Fresh(BackupPage,0);want(content.Children.OfType<Border>().Count()==1 && new[]{"Backup","Welcome guide","Diagnostics","Remove Hopscura"}.All(s=>text(s)!=null) && Under(content).OfType<Button>().Where(Shows).All(b=>at(b).X>at(content).X+content.Bounds.Width/2),"Backup and help is not one card with its buttons on the right");
  // One line for each event, with all of it in the tip.
  Fresh(ActivityPage,0);var told=(DockPanel)text("Connected to Oslo").Parent;want(told.Bounds.Height<=24 && (ToolTip.GetTip(told) as string??"").Contains("From the app"),"An event takes "+told.Bounds.Height+": "+ToolTip.GetTip(told));
 }
 void Eight(Action<bool,string> want,Action<string> press,Func<string,Button> named){
  string hk="HKEY_CURRENT_USER\\"+HK;Func<List<string>> words=()=>Under(Find<Grid>("Root")).OfType<TextBlock>().Where(Shows).Select(t=>t.Text??"").ToList();
  Func<Grid[]> row=()=>new[]{killTile,dnsTile,latencyTile,checkTile,lastTile}.Where(t=>Shows(t)).ToArray();
  if(scene=="connected" || scene=="disconnected"){
   Func<Control,double> at1=c=>c.TranslatePoint(new Point(0,0),Find<Grid>("Root")).Y;Fresh(0,0);var tops=row().Select(t=>t.Bounds.Y).Distinct().ToArray();
   want((scene=="connected"?row().Length==4:row().Length>0) && tops.Length==1,"The figures are not one row: "+row().Length+" in "+tops.Length+" rows");want(row().All(t=>t.Bounds.Height==StripHeight),"The figures are not equally high: "+string.Join(" ",row().Select(t=>t.Bounds.Height)));
   // The panel and what is under it stay where they are when a job starts.
   state.Remove("port");UpdateOverview();if(killTip.Visibility==Visibility.Visible){Save("KillTip",0);UpdateOverview();Lay();}Save("HostTip",0);UpdateOverview();Lay();Lay();      // Twice: the map takes what the tips leave in the next pass.
   double panel=at1(hero),strip=at1(link);busy=true;lastAction="connect";foreign=false;runNow=new Map();stageNow=new Map{{"stage","ranked"},{"city","Oslo"},{"time",Now}};UpdateOverview();Lay();Lay();
   want(Math.Abs(at1(hero)-panel)<1 && hero.Bounds.Height==PanelHeight && Shows(jobRow) && Shows(tiles) && !Shows(connectionDetail) && Math.Abs(at1(link)-strip)<1,"Something moves while connecting: the keys from "+panel+" to "+at1(hero)+", the state from "+strip+" to "+at1(link));
   want(Shows(progress),"There is no progress bar while connecting");want(jobText.Text=="Best match: Oslo" && Shows(jobText),"The step while connecting: "+jobText.Text);
   Action<string,string> chose=(entry,ex)=>want(relay.Text==entry && exit.Text==ex,"While "+lastAction+", "+S(stageNow,"stage")+": "+relay.Text+" and "+exit.Text+", not "+entry+" and "+ex);
   chose("Choosing…","Choosing…");stageNow=new Map{{"stage","connecting"},{"city","Oslo"}};UpdateOverview();chose("Choosing…","Oslo");
   if(scene=="connected"){
    lastAction="entry";stageNow=new Map{{"stage","lists"},{"entry",true}};UpdateOverview();chose("Choosing…","Amsterdam");
    lastAction="disconnect";stageNow=new Map{{"stage","disconnecting"}};disconnecting=true;UpdateOverview();chose("Brussels","Amsterdam");want(route.Opacity<1,"The servers do not fade while disconnecting");disconnecting=false;
   }
   lastAction="connectExit";goingTo="Dublin";stageNow=new Map{{"stage","lists"}};UpdateOverview();chose("Choosing…","Dublin");busy=false;lastAction="connect";Forget();
   // Long lists show one row, with the one that matters first and the rest behind the last key.
   Fresh(0,0);foreach(string n in new[]{"A1","A2","A3","A4","Zed"})Fake.SetValue(hk+"\\Profiles",n,"{\"where\":\"Abroad\"}");Fake.SetValue(hk,"LastProfile","\"Zed\"");Fake.SetValue(hk,"ActiveProfile","{\"exit\":\"mullvad-nl-ams-wg-006\",\"profile\":\"Zed\"}");
   Save("Favourites",new[]{"aaa","bbb","ccc","ddd","nl-ams-wg-006"}.Select(x=>new Map{{"id","mullvad-"+x},{"server",x},{"city",x},{"country","NL"}}).ToArray());Open(0);Lay();
   Func<Panel,int> lines=p=>p.Children.Count;
   // In one row where there is room for every name, as on a small screen there may not be.
   Func<Cells,bool> row1=p=>(p.Bounds.Height==KeyHeight)==(p.Bounds.Width>=p.Least*p.Children.Count+p.Gap*(p.Children.Count-1));
   want(lines(placeList)==4 && lines(favouriteList)==2 && row1(placeList) && row1(favouriteList),"The lists show "+lines(placeList)+" profiles and "+lines(favouriteList)+" favourites, in "+placeList.Bounds.Size+" and "+favouriteList.Bounds.Size+", with at least "+placeList.Least+" and "+favouriteList.Least+", text "+zoom+", window "+window.Bounds.Size);want(Under(placeList.Children[0]).OfType<TextBlock>().Any(t=>t.Text=="Zed"),"The profile that matters is not on top");
   if(scene=="connected")want(Under(favouriteList.Children[0]).OfType<Button>().Any(b=>AutomationProperties.GetName(b)=="nl-ams-wg-006, in use") && Choices(addFavourite)=="Add to favourites|Any server in Amsterdam","The favourite in use is not on top, or can be added again");
   press("Show all 8");want(lines(placeList)==9,"All profiles: "+lines(placeList));press("Show fewer");want(lines(placeList)==4,"Fewer profiles: "+lines(placeList));press("Show all 5");want(lines(favouriteList)==6,"All favourites: "+lines(favouriteList));
   want(Under(placeList).OfType<Button>().Count(b=>(AutomationProperties.GetName(b)??"").StartsWith("More for "))==3,"Not every profile has a menu");Pick(Under(placeList).OfType<Button>().First(b=>AutomationProperties.GetName(b)=="More for Zed"),"Edit");want(page==1 && editor!=null && editor.Name=="Zed","Edit opens "+Pages[page]);editor=null;
  }
  if(scene=="connected"){
   // Which country it is can be seen by pointing at a server or a favourite.
   Fresh(0,0);want((ToolTip.GetTip(cityA) as string??"").StartsWith("Brussels, Belgium\nBRU-001") && (ToolTip.GetTip(cityB) as string??"").StartsWith("Amsterdam, Netherlands\nnl-ams-wg-006"),"The countries of the servers: "+ToolTip.GetTip(cityA)+", "+ToolTip.GetTip(cityB));
   want(Under(favouriteList).OfType<Button>().Where(b=>b.Classes.Contains("deck")).All(b=>(ToolTip.GetTip(b) as string??"").Contains("Ireland")),"A favourite does not say its country");
   // The map shows each state. Lit squares are only for a route in use.
   Catalog();Fresh(0,0);want(map.Drawn,"The map has no places");
   // What is behind the servers and the three dots.
   Fresh(0,0);want(Choices(cityA)=="Entry server BRU-001|Hosted by DataPacket|Change entry|Entry server rules","The menu of the entry server: "+Choices(cityA));want(Choices(cityB).StartsWith("Exit server nl-ams-wg-006|") && Choices(cityB).EndsWith("|Change exit|Other server in Amsterdam|Choose a city or server…|Never use this server"),"The menu of the exit server: "+Choices(cityB));
   Fake.Answer=0;foreach(var (b0,item,does2) in new (Func<Button>,string,string)[]{(()=>cityA,ChangeEntry,"entry"),(()=>cityB,"Other server in Amsterdam","city"),(()=>cityB,ChangeExit,"connect")}){Fresh(0,0);Pick(b0(),item);var sent=File.Exists(F("request.json"))?Parse(File.ReadAllText(F("request.json"))):new Map();want(sent.Count>0,item+" asks for nothing: "+notice.Text);to.WriteLine("DID\t"+scene+"\tOverview\t"+item+"\t"+Json.Serialize(sent));}
   Fresh(0,0);Pick(cityA,"Entry server rules");want(page==5,"Entry server rules opens "+Pages[page]);
   Fresh(0,0);policy=Parse("{\"relay\":\"BRU-001\"}");Choices(cityA);want(Choices(cityA).Contains("Your rules always use this one") && !((ContextMenu)cityA.DataContext).Items.OfType<MenuItem>().First(m=>ChangeEntry.Equals(m.Header)).IsEnabled,"A chosen entry server can be changed: "+Choices(cityA));policy=new Map();
   Fresh(0,0);var dots=Under(favouriteList).OfType<Button>().First(b=>AutomationProperties.GetName(b)=="More for ie-dub-wg-101");want(Choices(dots)=="Ireland|ie-dub-wg-101|Rename…|Remove from favourites|Never use this server","The menu of a favourite: "+Choices(dots));Pick(dots,"Remove from favourites");want(Favourites().Count==0 && named("Undo")!=null,"Removing a favourite");press("Undo");want(Favourites().Count==1,"Undo of a favourite");
   Fresh(0,0);want(Shows(addFavourite),"This exit cannot be added");want(Choices(addFavourite)=="Add to favourites|This server|Any server in Amsterdam","What can be added: "+Choices(addFavourite));Pick(addFavourite,"This server");want(Favourites().Count==2,"Adding this exit");
   // A slow connection says so, with what can be done about it beside it.
   Fresh(0,0);want(!Shows(latencyNote) && !Shows(switchRoute),"A normal connection has a note");state["health"]="slow";UpdateOverview();Lay();want(Shows(routeCard) && Shows(switchRoute) && latencyNote.Text=="Slow","A slow connection does not offer another exit");
   // What is planned is in the bar of the other pages. Overview has only what just happened.
   Fresh(0,0);feedbackUntil=0;ShowNotice();want(notice.Text=="" && !Shows(word),"Over the map it says "+notice.Text);Note("Saved.");Lay();want(Shows(word) && Shows(notice) && notice.Text=="Saved.","A message does not show on Overview");
   feedbackUntil=0;Open(1);feedbackUntil=0;ShowNotice();Lay();want(notice.Text.StartsWith("Network: Home") && notice.Text.EndsWith(" with Work") && Shows(dot) && Shows(notice),"The bar says "+notice.Text);Save("Schedules",new Map[0]);ShowNotice();want(notice.Text=="Network: Home" && Shows(dot),"With nothing planned the bar says "+notice.Text);
   // Rules that belong to the profile in use are not "still" there.
   Fresh(0,0);Fake.SetValue(hk,"LastProfile","\"\"");policy=Parse("{\"exclude\":\"FR\"}");UpdateOverview();want(InUse()=="" || !Shows(filterRow),"The rules of the profile in use are said to still apply");policy=new Map();
   // A profile that was changed says so, until it is connected with again.
   Fresh(0,0);Fake.SetValue(hk,"ActiveProfile","{\"exit\":\"mullvad-nl-ams-wg-006\",\"profile\":\"Travel\"}");edited="";UpdateOverview();Lay();want(!Under(placeList).OfType<TextBlock>().Any(t=>t.Text=="Reconnect"),"A profile says it changed before it did");
   Edited("Travel");UpdateOverview();Lay();var again=Under(placeList.Children[0]).OfType<Button>().First();want(Under(again).OfType<TextBlock>().Any(t=>t.Text=="Reconnect") && AutomationProperties.GetName(again)=="Reconnect with Travel" && again.IsEnabled,"A changed profile does not offer to reconnect");edited="";
   foreach(string n in new[]{"Travel",Mine}){Fresh(0,0);Fake.SetValue(hk+"\\Profiles",Mine,"{\"where\":\"Abroad\"}");Fake.SetValue(hk,"ActiveProfile","{\"exit\":\"mullvad-nl-ams-wg-006\",\"profile\":\""+n+"\"}");Open(1);EditProfile(n);Lay();var turn=Under(content).OfType<CheckBox>().First(b=>Shows(b));turn.IsChecked=turn.IsChecked!=true;Pump();if(n==Mine){AutoSave();AutoSave();}else press("Save profile");want(edited==n,"Changing "+n+" in its form is not noticed on Overview: "+edited+", "+notice.Text);editor=null;edited="";}
   Fresh(ActivityPage,0);File.WriteAllText(F("routes.ndjson"),"{\"ms\":30,\"time\":"+Now+",\"entry\":\"BE\",\"country\":\"NL\",\"relay\":\"BRU-001\",\"exit\":\"x\"}\n");state["transport"]="QUIC";state["port"]=443;state["sampleAt"]=Now;Open(ActivityPage);Lay();want(words().Contains("Connected over QUIC, port 443."),"Route history does not say how it is connected");
   // One name for each thing, wherever it is. Release notes are the only place for the old ones.
   var tray1=new Forms.ToolStripItemCollection();Fresh(0,0);FillTray(tray1);var menu=tray1.OfType<Forms.ToolStripMenuItem>().Select(i=>i.Text).ToList();var search=Everything().Select(h=>h.Title).ToList();
   foreach(string n in new[]{ChangeExit,ChangeEntry,"Other server in Amsterdam"})want(menu.Contains(n) && search.Contains(n) && (Choices(cityA)+"|"+Choices(cityB)).Split('|').Contains(n),"Not everywhere: "+n);
   want(ShortcutNames.Contains(ChangeExit) && ShortcutNames.Contains(ChangeEntry) && ShortcutNames.Contains("Other server in the same city") && TrayStatus().StartsWith("VPN is on"),"The shortcuts or the tray use other names: "+TrayStatus());
   state["state"]="disconnected";want(TrayStatus()=="VPN is off","The tray while off: "+TrayStatus());state["killSwitch"]="blocking";want(TrayStatus()==Headline(false) && TrayStatus()=="Internet blocked","The tray while blocked: "+TrayStatus());
   var old=new System.Text.RegularExpressions.Regex("Find(ing)? a new|New (exit|entry)|Same city|Another server|Connection settings|Not connected|Update the helper|Set up Hopscura|Where to\\?");
   foreach(int p in NavOrder){Fresh(p,0);foreach(var t in words().Where(t=>old.IsMatch(t)))want(false,"An old name on "+Pages[p]+": "+t);}
   foreach(var t in menu.Concat(search).Where(t=>old.IsMatch(t)))want(false,"An old name: "+t);
  }
  if(scene=="blocked"){
   Fresh(0,0);want(words().Count(t=>t.Contains("nternet blocked"))==1,"Internet blocked is said "+words().Count(t=>t.Contains("nternet blocked"))+" times");want(connectionDetail.Text.StartsWith("The kill switch is on") && !Shows(route) && hero.Bounds.Height==PanelHeight,"The panel while blocked is "+hero.Bounds.Height+" high");
   if(Os.Win){want(Under(hero).OfType<Button>().Count(b=>Shows(b) && b.Content as string==KillOffTitle)==1,"Turning the kill switch off is not in the panel");press(KillOffTitle);var asked=File.Exists(F("request.json"))?Parse(File.ReadAllText(F("request.json"))):new Map();want(S(asked,"action")=="killswitch" && S(asked,"mode")=="off","Turn off kill switch asks for "+Json.Serialize(asked));}
  }
 }
 // What the pages say stays true when something changes meanwhile.
 void Honest(Action<bool,string> want){
  string hk="HKEY_CURRENT_USER\\"+HK;Func<string> words=()=>string.Join(" | ",Under(content).OfType<TextBlock>().Where(Shows).Select(t=>t.Text));
  // Search: while something runs, its first line cancels. So it may not be called Connect or Disconnect.
  Func<List<string>> found=()=>Everything().Select(h=>h.Title).ToList();
  if(scene=="connected" || scene=="disconnected"){
   Fresh(0,0);want(found().Contains(scene=="connected"?"Disconnect":"Connect") && !found().Contains("Cancel"),"Search does not offer the connection");
   busy=true;lastAction="connect";stageNow=new Map{{"stage","ping"},{"time",Now}};want(!found().Contains("Connect") && !found().Contains("Disconnect") && found()[0]=="Cancel","While connecting, search offers "+found()[0]+", which cancels");
   stageNow=new Map{{"stage","connected"},{"time",Now}};want(!found().Contains("Connect") && !found().Contains("Disconnect") && !found().Contains("Cancel"),"Search offers "+found()[0]+" for something that has ended");Forget();busy=false;
  }
  if(scene=="setup"){Fresh(0,0);want(!found().Contains("Connect") && found()[0]==SetupState,"Before setup, search offers "+found()[0]);}
  // A privacy check says something about the DNS and connection of that moment.
  Action<string,string> checkedWith=(dns,server)=>{Fresh(CheckPage,0);busy=false;Fake.SetValue(hk,"PrivacyReport",Json.Serialize(new Map{{"time",Now-60000},{"server",server},{"dns",dns},{"mullvad",true},{"dnsOk",true},{"checked",2},{"ipv6","none"}}));FillPrivacy();Lay();};
  if(scene=="connected"){
   string mine=S(Dns,"provider"),here=S(state,"server");checkedWith(mine,here);want(words().Contains("Everything checked is private") && !words().Contains("since."),"A check of now: "+words());
   checkedWith("quad9",here);want(words().Contains("Quad9 answers them") && words().Contains("changed DNS provider since"),"A check with another DNS provider: "+words());
   checkedWith(mine,here);((Map)state["dns"])["provider"]="cloudflare";((Map)state["dns"])["name"]="Cloudflare";UpdateChecks();Lay();want(words().Contains("changed DNS provider since"),"The page does not follow a change of DNS");
   checkedWith(S(Dns,"provider"),here);state["server"]="ie-dub-wg-101";UpdateChecks();Lay();want(words().Contains("You have moved to ie-dub-wg-101 since"),"The page does not follow a change of exit");
  }
  if(scene=="disconnected"){checkedWith("quad9","nl-ams-wg-006");want(words().Contains("The VPN is off now"),"While off, the last check says: "+words());
   want(Under(content).OfType<TextBlock>().Where(t=>t.Text.StartsWith("Everything checked")).All(t=>t.Foreground!=B(Good)),"While off, the last check is still green");}
  // Tomorrow is not today.
  {var at=new DateTime(2026,3,2,20,0,0);string next=NextUp(new List<Map>(),new DateTimeOffset(at.AddHours(12)).ToUnixTimeMilliseconds(),at);want(next=="Changes exit tomorrow after 08:00","Next: "+next);
   Fresh(AutoPage,0);Save("RotateHours",24);state["rotateAt"]=Now+24*3600000L-60000;UpdateRotation();want(rotateNext.Text.Contains("tomorrow"),"The next change of exit: "+rotateNext.Text);Save("RotateHours",0);}
  want(Span(7200)=="2 h" && Span(7260)=="2 h 1 min" && Span(120)=="2 min","A time in words: '"+Span(7200)+"'");
  // A backup has the providers that lookups are spread over, because profiles and schedules use them.
  Func<string,Backup> back=spread=>ReadBackup(BackupText(new KeyValuePair<string,Map>[0],new List<Map>(),k=>k=="DnsSpread"?spread:""));
  want(S(back("quad9,cloudflare").Settings,"DnsSpread")=="quad9,cloudflare","A backup leaves out the providers to spread over");want(!back("quad9,nobody").Settings.ContainsKey("DnsSpread") && !back("quad9,quad9").Settings.ContainsKey("DnsSpread"),"A backup brings back providers that do not work");
  // Names that Windows keeps for devices cannot be a file, so such a profile would be lost.
  var odd=ReadBackup(Json.Serialize(new Map{{"app","Hopscura"},{"format",1},{"profiles",new Map{{"con",PrivateProfile("NL")},{"LPT1",PrivateProfile("NL")},{"Console",PrivateProfile("NL")}}}}));want(odd.Profiles.Count==1 && odd.Profiles.ContainsKey("Console") && odd.Skipped==2,"Profiles with a name of Windows: "+string.Join(" ",odd.Profiles.Keys));
  if(scene!="setup"){Fresh(1,3);Under(content).OfType<TextBox>().First().Text="aux";Under(root1()).OfType<Button>().First(b=>"Save profile".Equals(b.Content)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();want(!Names().Contains("aux") && notice.Text.Contains("Windows"),"Saving a profile called aux: "+notice.Text);editor=null;}
 }
 Control root1(){return Find<Grid>("Root");}
}
