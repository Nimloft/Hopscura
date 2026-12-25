// Part of tests/ui.ps1: presses everything in the app. Windows, the internet, dialogs and the registry are replaced by Fake.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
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
  return Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/c exit 0"){UseShellExecute=false,CreateNoWindow=true});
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
  requested=0;busy=scene=="busy";installing=waiting=expecting=cancelling=siteBusy=false;tasks=null;editor=null;step=p==WelcomePage?at:0;ready=scene!="setup";lastAction="connect";
  portHidden="";answered="";setup.IsEnabled=true;picked=false;activityKind=0;
  state=Parse(scene=="disconnected"?"{\"state\":\"disconnected\",\"killSwitch\":\"off\",\"network\":\"Home\"}":scene=="setup"?"{}":Connected);
  if(scene=="tips" || scene=="hosts")state.Remove("port");      // Its warning takes the place of the tips.
  if(scene=="blocked"){state["killSwitch"]="blocking";state["state"]="connecting";state["offer"]=new Map{{"id","1"},{"app","game.exe"},{"profile","Travel"},{"opened",true}};}
  // Profiles has forms: a new one, My settings and a saved one. The fourth is the one for maximum privacy. From 100 up, everything that is folded away is open.
  Open(p);if(p==1 && at%100>0){if(at%100==4)NewPrivate();else EditProfile(at%100==1?"":at%100==2?Mine:"Travel");}UpdatePage();Lay();
  if(at>=100){foreach(var x in Folded())((Action)x.Tag)();Lay();}
 }
 List<FrameworkElement> Folded(){return Under(content).Where(e=>e.Tag is Action).ToList();}
 void Lay(){var r=Find<Grid>("Root");r.Measure(new Size(1070,2600));r.Arrange(new Rect(0,0,1070,2600));r.UpdateLayout();}
 static void Pump(){var f=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(new Action(()=>f.Continue=false),DispatcherPriority.ApplicationIdle);Dispatcher.PushFrame(f);}
 static bool Shows(FrameworkElement e){for(DependencyObject x=e;x!=null;x=VisualTreeHelper.GetParent(x)){var u=x as UIElement;if(u!=null && u.Visibility!=Visibility.Visible)return false;}return true;}
 static string Words(FrameworkElement e){
  string name=System.Windows.Automation.AutomationProperties.GetName(e);var c=e as ContentControl;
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
 string before,after;
 void Around(Action a){notice.Text="";before=Look();a();Pump();
  // What follows once Windows has asked for permission.
  for(var w=Stopwatch.StartNew();installing && w.ElapsedMilliseconds<5000;Pump())System.Threading.Thread.Sleep(20);
  Lay();after=Look();}
 void PressAll(string which){
  scene=which;new Application();Directory.CreateDirectory(dir);Build();tray=new Forms.NotifyIcon();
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
       x.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
      });
     },c.Quiet);
    }
   }
  }
  // The guide's own steps.
  if(scene=="tips"){Fresh(WelcomePage,0);wantKill=true;Fake.Answer=0;Begin();var names=tasks.Select(t=>t.Name).ToList();for(int i=0;i<names.Count;i++){int n=i;Report1("Guide",names[n],()=>{Fresh(WelcomePage,0);wantKill=true;Begin();var all=tasks;Around(()=>Safe(all[n].Go));},false);}}
  if(scene=="tips")ScrollList();
  if(brief){Finish(pressed);return;}
  // What a second press reaches: the report is copied exactly as it is shown, and the whole timeline can be opened.
  Action<bool,string> want=(ok,what)=>{if(!ok)to.WriteLine("BUG\t"+scene+"\t"+what);};
  Func<string,Button> named=n=>Targets().OfType<Button>().FirstOrDefault(b=>b.Content as string==n);
  Action<string> press=n=>{pressed++;named(n).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Pump();Lay();};
  // A named profile on Overview: its tags open and close, and its options can be taken over, after asking when that replaces something.
  string hk="HKEY_CURRENT_USER\\"+HK,travel="{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"FR\",\"relay\":{\"only\":\"\",\"exclude\":\"FR\"},\"privacy\":true,\"test\":true,\"strict\":true,\"separate\":true,\"owned\":true}";
  Action<string> chosen=mine=>{Fresh(0,0);Fake.SetValue(hk+"\\Profiles","Travel",travel);if(mine!="")Fake.SetValue(hk+"\\Profiles",Mine,mine);Fake.SetValue(hk,"LastProfile","\"Travel\"");Open(0);Lay();};
  Func<string> own=()=>Fake.GetValue("HKEY_CURRENT_USER\\"+HK+"\\Profiles",Mine,"") as string;
  // The slow limit is saved as it is typed, when it can be used.
  Fresh(6,0);slowPercent.Text="70";want(Value("SlowPercent")=="70" && Value("SlowExtraMs")=="20","The slow limit as typed");slowPercent.Text="7000";slowExtra.Text="";want(Value("SlowPercent")=="70" && Value("SlowExtraMs")=="20" && limitExample.Text.StartsWith("Not saved"),"A slow limit that cannot be used");
  // Speed: five results, then all.
  foreach(int n in new[]{5,6,40}){
   Fresh(0,0);Fake.SetValue("HKEY_CURRENT_USER\\"+HK,"Benchmarks",Json.Serialize(Enumerable.Range(0,n).Select(i=>new Map{{"time",Now-i*60000},{"relay","R"+i},{"exit","x"},{"ms",30},{"jitter",1},{"failed",0},{"attempts",5}}).ToArray()));Open(3);Lay();
   Func<int> lines=()=>Under(content).OfType<TextBlock>().Where(Shows).Count(t=>t.Text.EndsWith(" → x"));int few=lines();if(n>5)press("Show more");
   want(few==5 && lines()==Math.Min(n,30) && named("Show more")==null,n+" results: "+few+" and then "+lines());
  }
  // A favourite that was removed can be put back in its place, until the list changes or the page is left.
  string hkcu="HKEY_CURRENT_USER\\"+HK;Func<string> kept4=()=>string.Join(" ",Favourites().Select(f=>S(f,"server")));
  Func<string,string> fav=c=>"{\"id\":\"mullvad-"+c+"\",\"server\":\""+c+"\",\"city\":\""+c+"\",\"country\":\"IE\"}";
  Action<int> three=n=>{Fresh(0,0);Fake.SetValue(hkcu,"Favourites","["+string.Join(",",new[]{"aaa","bbb","ccc"}.Take(n).Select(fav))+"]");Open(0);Lay();};
  Action<string> drop1=n=>{pressed++;Targets().OfType<Button>().First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Remove "+n).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Pump();Lay();};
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
  // The menu on Firewall.
  foreach(string item in new[]{"Update server list","Restore defaults"}){string name=item;pressed++;Report1("Firewall",name,()=>{Fresh(5,0);var drop=(ContextMenu)Under(content).OfType<Button>().Select(b=>b.DataContext).First(x=>x is ContextMenu);Around(()=>drop.Items.OfType<MenuItem>().First(x=>x.Header as string==name).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));},false);}
  // The kill switch goes back after a no, and shows what was asked for after a yes.
  if(scene=="connected" || scene=="disconnected")foreach(int answer in new[]{-1,0}){
   Fresh(5,0);Fake.Answer=answer;killBox.IsChecked=true;Pump();want((killBox.IsChecked==true)==(answer==0) && File.Exists(F("request.json"))==(answer==0),"The kill switch after answer "+answer);
   UpdateKill();want((killBox.IsChecked==true)==(answer==0),"The kill switch a second later");
  }
  // It also shows the right thing while the question is open, while Windows works on it, and on a page that is opened meanwhile.
  if(scene=="connected"){
   bool? during=null;Fresh(5,0);Fake.Answer=0;Fake.Asked=()=>{UpdateKill();during=killBox.IsChecked;};killBox.IsChecked=true;Pump();Fake.Asked=null;
   want(during==true,"The kill switch goes back while its question is open");
   Open(0);Open(5);want(killBox.IsChecked==true,"The kill switch looks off on a page opened while it is being turned on");
   busy=false;UpdateKill();want(killBox.IsChecked==false,"The kill switch looks on after turning it on failed");
  }
  if(scene=="blocked"){
   Fresh(5,0);installing=true;Open(5);want(killBox.IsChecked==true,"The kill switch looks off while something is installed");installing=false;
   Fresh(5,0);busy=true;lastAction="killswitch";Open(5);want(killBox.IsChecked==true,"The kill switch looks off while a key changes it");
   Fresh(5,0);killBox.IsChecked=false;want(installing || busy,"Turning it off was not asked for");want(killBox.IsChecked==false,"The kill switch jumps back while it is being turned off");Around(()=>{});
  }
  if(scene=="setup"){Fresh(5,0);var i=killBox.Tag as Button;want(!killBox.IsEnabled && ToolTipService.GetShowOnDisabled(i),"The explanation of the kill switch cannot be read before setup");}
  Fake.Answer=-1;
  // Staying with unsaved changes keeps them, wherever the way out was.
  foreach(string to1 in new[]{"Edit Work","Edit My settings",OwnedTitle}){
   Fresh(1,3);var field=Under(content).OfType<TextBox>().First();field.Text="Trip";Fake.Answer=-1;Fake.Log.Clear();Everything().First(x=>x.Title==to1).Go();Pump();
   want(Fake.Log.Any(l=>l.StartsWith("ask ")) && editor!=null && editor.Name=="Travel" && Under(content).OfType<TextBox>().First().Text=="Trip","Unsaved changes are lost by the search result "+to1);editor=null;
  }
  // A profile this version does not understand must not take the page with it.
  Fresh(0,0);Fake.SetValue(hk+"\\Profiles","Odd","{\"where\":\"Abroad\",\"dns\":{\"provider\":\"nobody\"}}");Fake.SetValue(hk+"\\Profiles","Broken","{");
  try{Open(1);Lay();want(Targets().OfType<Button>().Count(b=>System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Edit "))==5,"Not every profile is in the list");EditProfile("Odd");Lay();editor=null;EditProfile("Broken");Lay();editor=null;}catch(Exception e){want(false,"One odd profile breaks the list: "+e.Message);}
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
   EditProfile("Work");Lay();Fake.Answer=0;press("Delete");Fake.Answer=-1;want(olds()=="" && Names().Length==0,"An old name outlives its profile: "+olds());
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
   start();rename("Travel","Trip",-1);Fake.SetValue(root,"Travel",travel);EditProfile("Travel");Lay();Fake.Answer=0;press("Delete");Fake.Answer=-1;want(olds()=="","Deleting a profile leaves its name for another: "+olds());editor=null;
   start();rename("Travel","no good",-1);want(string.Join(" ",Names())=="Travel Work" && editor!=null,"A name that is not allowed");editor=null;
  }
  // Maximum privacy: saved as it is shown, and its list follows the settings of the PC without touching the form.
  Fresh(1,4);want(Names().Length==2,"Maximum privacy is saved before anyone chose to");
  Func<string,Button> offer1=t=>Targets().OfType<Button>().FirstOrDefault(b=>System.Windows.Automation.AutomationProperties.GetName(b)==t);Func<string,bool> can=t=>offer1("Turn on: "+t)!=null;string farOff="Turn off: Local networks behind your router";
  if(scene=="connected" || scene=="disconnected"){
   Under(content).OfType<TextBox>().First().Text="Mine-too";state["killSwitch"]="off";state["obscura"]=new Map{{"quantum",false},{"padding",true},{"lan",true}};UpdatePage();Lay();
   want(offer1(farOff)!=null,"Local networks cannot be turned off for maximum privacy");
   want(can("Kill switch") && can("Post-quantum tunnel") && !can("Packet padding") && can("New WireGuard key for every connection"),"What can be turned on for maximum privacy");
   state["killSwitch"]="on";((Map)state["obscura"])["quantum"]=true;((Map)state["obscura"])["lan"]=false;Save("KeyChange","connect");UpdatePage();Lay();
   want(!Targets().OfType<Button>().Any(b=>b.Content as string=="Turn on" || b.Content as string=="Turn off") && Under(content).OfType<TextBox>().First().Text=="Mine-too","What is on is still offered, or the form was lost");
  }
  if(scene=="connected"){
   Fresh(1,4);state["obscura"]=new Map{{"lan",true}};UpdatePage();Lay();pressed++;offer1(farOff).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Pump();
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
  zoom=1.5;Fresh(5,0);var large=(ContextMenu)Under(content).OfType<Button>().Select(b=>b.DataContext).First(x=>x is ContextMenu);want(large.LayoutTransform.Value.M11==1.5,"The menu ignores the text size");zoom=1;
  // A mistake inside a closed group opens it.
  Fresh(1,3);Func<bool> shut=()=>!Under(content).OfType<TextBlock>().Where(Shows).Any(t=>t.Text==HostTitle);want(shut(),"The groups start closed");
  Under(content).OfType<TextBox>().First(t=>System.Windows.Automation.AutomationProperties.GetName(t)==HostTitle).Text="Nobody";Fake.Answer=-1;press("Save profile");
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
  want(go(0,Key.D2,ModifierKeys.Control)==1 && go(0,Key.D5,ModifierKeys.Control)==6 && go(6,Key.NumPad1,ModifierKeys.Control)==0,"Ctrl and a number opens page "+page);
  want(go(0,Key.D6,ModifierKeys.Control)==0 && go(0,Key.D2,ModifierKeys.None)==0 && go(0,Key.D2,ModifierKeys.Control|ModifierKeys.Alt)==0,"Another key opens page "+page);
  want(go(1,Key.Tab,ModifierKeys.Control)==2 && go(AutoPage,Key.Tab,ModifierKeys.Control)==1 && go(1,Key.Tab,ModifierKeys.Control|ModifierKeys.Shift)==AutoPage && go(0,Key.Tab,ModifierKeys.Control)==0 && go(1,Key.Tab,ModifierKeys.None)==1,"Ctrl+Tab opens page "+page);
  Fresh(1,3);OnKey(Key.Escape,ModifierKeys.None,false);want(editor==null && page==1 && named("New profile")!=null,"Esc does not leave the form");
  foreach(var way in new[]{Key.Escape,Key.D1}){
   Fresh(1,3);Under(content).OfType<TextBox>().First().Text="Trip";Fake.Log.Clear();Fake.Answer=-1;OnKey(way,way==Key.Escape?ModifierKeys.None:ModifierKeys.Control,false);
   want(page==1 && editor!=null && Fake.Log.Any(l=>l.StartsWith("ask ")) && Under(content).OfType<TextBox>().First().Text=="Trip",way+" loses unsaved changes");editor=null;
  }
  // Search results, the tray menu, the mini window and shortcuts.
  Fresh(0,0);var hits=Everything().Select(h=>h.Title).ToList();
  foreach(var h in hits){pressed++;string title=h;Report1("Search",title,()=>{Fresh(0,0);var hit=Everything().First(x=>x.Title==title);Around(()=>Safe(hit.Go));},title=="Overview");}
  Func<Forms.ContextMenuStrip> menu=()=>{var m=new Forms.ContextMenuStrip();FillTray(m.Items);return m;};
  Func<Forms.ContextMenuStrip,List<Forms.ToolStripItem>> flat=m=>m.Items.Cast<Forms.ToolStripItem>().SelectMany(x=>new[]{x}.Concat(x is Forms.ToolStripMenuItem?((Forms.ToolStripMenuItem)x).DropDownItems.Cast<Forms.ToolStripItem>():new Forms.ToolStripItem[0])).Where(x=>x.Enabled && !(x is Forms.ToolStripSeparator) && !(x is Forms.ToolStripMenuItem && ((Forms.ToolStripMenuItem)x).HasDropDownItems) && !new[]{"Exit","Show Hopscura","Mini window","Set up Hopscura"}.Contains(x.Text)).ToList();
  foreach(var text in flat(menu()).Select(x=>x.Text).ToList()){pressed++;string t=text;Report1("Tray",t,()=>{Fresh(0,0);var item=flat(menu()).First(x=>x.Text==t);Around(()=>item.PerformClick());},false);}
  Report1("Mini window","main button",()=>{Fresh(0,0);MiniCard(()=>{},()=>{});Around(()=>miniGo.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));},false);
  for(int n=1;n<=ShortcutIds.Length;n++){int k=n;pressed++;Report1("Shortcut",ShortcutNames[k-1],()=>{Fresh(0,0);bool h=false;Around(()=>OnShortcut(IntPtr.Zero,0x0312,new IntPtr(k),IntPtr.Zero,ref h));},false);}
  Finish(pressed);
 }
 // The list under a country field: scrolling it keeps it open, scrolling the page closes it, and nothing in it takes the keyboard from the field.
 // Only a window that is on show has events like these, so it is shown outside the screen.
 void ScrollList(){
  Action<bool,string> want=(ok,what)=>{if(!ok)to.WriteLine("BUG\t"+scene+"\tCountry list\t"+what);};
  window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-9000;window.Top=0;window.Width=1000;window.Height=720;window.ShowInTaskbar=false;window.ShowActivated=false;
  foreach(string label in new[]{"Never use on either hop",HostTitle}){
  Fresh(1,101);window.Show();Find<Grid>("Root").InvalidateMeasure();Pump();
  var popup=Below(content).OfType<Popup>().First(x=>Under((StackPanel)x.Parent).OfType<TextBlock>().Any(t=>t.Text==label));popup.Child.Opacity=0;var search=Under((StackPanel)popup.Parent).OfType<TextBox>().First();
  Action open=()=>{search.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,0,null,search){RoutedEvent=System.Windows.Input.Keyboard.GotKeyboardFocusEvent});Pump();};
  open();var inside=(ScrollViewer)((Border)popup.Child).Child;want(popup.IsOpen && inside.ScrollableHeight>(label==HostTitle?100:200),"It does not open");
  inside.ScrollToVerticalOffset(110);Pump();want(popup.IsOpen && inside.VerticalOffset>100,"It closes when it is scrolled");
  if(!popup.IsOpen)open();
  want(!Under(popup.Child).OfType<Control>().Any(c=>c.Focusable && c.IsVisible),"Its scroll bar takes the keyboard from the field, which closes it: "+string.Join(", ",Under(popup.Child).OfType<Control>().Where(c=>c.Focusable).Select(c=>c.GetType().Name)));
  var page=Find<ScrollViewer>("Scroll");want(page.ScrollableHeight>0,"The page has nothing to scroll");
  page.ScrollToVerticalOffset(20);Pump();want(!popup.IsOpen,"It stays behind when the page moves");
  // A click anywhere else closes it and takes the keyboard away, also where there is nothing to press. One inside it does not.
  Action<UIElement> click=x=>{foreach(var kind in new[]{UIElement.PreviewMouseDownEvent,UIElement.MouseDownEvent})x.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=kind});Pump();};
  var frame=(Border)popup.PlacementTarget;
  foreach(string spot in new[]{"content","TitleText","Nav","FooterDot"}){
   var other=spot=="content"?(UIElement)content:(UIElement)Find<FrameworkElement>(spot);
   page.ScrollToVerticalOffset(0);Pump();page.Focus();search.Focus();if(!popup.IsOpen)open();search.Text="zz";Pump();click(frame);click((UIElement)popup.Child);want(popup.IsOpen,"A click inside closes it");
   bool typing=search.IsKeyboardFocused;click(other);
   want(!popup.IsOpen,"It stays open after a click on "+spot);want(typing && !search.IsKeyboardFocused && ((SolidColorBrush)frame.BorderBrush).Color==((SolidColorBrush)B("#424245")).Color,"The field keeps the keyboard after a click on "+spot+", had it: "+typing);
   search.Text="";
  }
  }
  // A field that is half out of sight comes into view when it gets the keyboard. Its list must survive that.
  Fresh(1,101);Find<Grid>("Root").InvalidateMeasure();Pump();
  var low=Below(content).OfType<Popup>().First(x=>Under((StackPanel)x.Parent).OfType<TextBlock>().Any(t=>t.Text==HostTitle));low.Child.Opacity=0;var input=Under((StackPanel)low.Parent).OfType<TextBox>().First();
  var view=Find<ScrollViewer>("Scroll");view.ScrollToVerticalOffset(view.VerticalOffset+input.TranslatePoint(new Point(0,0),view).Y-view.ViewportHeight+8);Pump();double from=view.VerticalOffset;
  input.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,0,null,input){RoutedEvent=System.Windows.Input.Keyboard.GotKeyboardFocusEvent});input.BringIntoView();Pump();
  want(view.VerticalOffset>from,"The field did not come into view: "+from+" to "+view.VerticalOffset);want(low.IsOpen,"The list closes when its field comes into view");
  view.ScrollToVerticalOffset(view.VerticalOffset-60);Pump();want(!low.IsOpen,"The list stays behind when the page moves later");
  editor=null;window.Hide();
 }
 static IEnumerable<object> Below(DependencyObject root){foreach(var c in LogicalTreeHelper.GetChildren(root)){yield return c;if(c is DependencyObject)foreach(var x in Below((DependencyObject)c))yield return x;}}
 void Finish(int pressed){
  foreach(var r in requests)to.WriteLine("REQUEST\t"+r);
  to.WriteLine("PRESSED\t"+pressed);to.Dispose();
 }
 [STAThread] static int Main(string[] args){
  try{new Desktop().PressAll(args[0]);return 0;}catch(Exception e){Console.WriteLine(e);return 1;}
 }
}
