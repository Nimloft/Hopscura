using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

// Backup, diagnostics, notifications and removal, all reached from Settings.
partial class Desktop {
 void ToolCards(){
  // One card. Each thing has its words on the left and its buttons on the right.
  var all=Box(content);bool begun=false;
  Func<string,string,StackPanel> part=(title,about)=>{
   if(begun)Add(all,new Border{Height=1,Background=B("#2A2826"),Margin=new Thickness(0,15,0,15)});begun=true;
   var row=Add(all,new DockPanel());var buttons=Line(row);DockPanel.SetDock(buttons,Dock.Right);buttons.VerticalAlignment=VerticalAlignment.Center;buttons.Margin=new Thickness(24,0,0,0);
   var words=Add(row,new StackPanel{VerticalAlignment=VerticalAlignment.Center});Text(words,title,17,White,true);Hint(words,about);return buttons;};
  var line=part("Backup","Your profiles, favourites, rules, schedules and settings in a file, with any NextDNS or Control D ID in a profile. Account keys, network names and history are left out.");
  Btn(line,"Export…",Export);Btn(line,"Import…",Import).Margin=new Thickness(0);
  line=part("Welcome guide",(Os.Win?"Goes through the helper, route, DNS and kill switch again.":"Goes through the helper, your route and DNS again."));
  Btn(line,"Open the guide",()=>{step=0;tasks=null;Open(WelcomePage);}).Margin=new Thickness(0);
  line=part("Diagnostics","For a bug report. It has no names, addresses, servers, countries or messages, and you see all of it before you copy it.");
  TextBox report=null;Button show=null,copy=null,hide=null;
  // What is copied is the text on screen, not a report made again.
  Action<bool> see=on=>{report.Text=on?Diagnostics():"";report.ScrollToHome();report.Visibility=copy.Visibility=hide.Visibility=on?Visibility.Visible:Visibility.Collapsed;show.Visibility=on?Visibility.Collapsed:Visibility.Visible;(on?copy:show).Focus();if(on)Reveal(report);};
  show=Btn(line,"Show diagnostics",()=>see(true));show.Margin=new Thickness(0);
  copy=Btn(line,"Copy",()=>{Clipboard.SetText(report.Text);Note("Copied.");},true);hide=Btn(line,"Hide",()=>see(false));hide.Margin=new Thickness(0);
  report=Named(Add(all,new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=300,FontFamily=Fixed,FontSize=13,Margin=new Thickness(0,12,0,0),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Visibility=Visibility.Collapsed}),"Diagnostics report");
  copy.Visibility=hide.Visibility=Visibility.Collapsed;
  line=part("Remove Hopscura",(Os.Win?"Turns the kill switch off, restores Obscura's own DNS, unblocks every entry server and removes the background helper. Obscura itself is not changed.":"Run sudo ./install.sh remove in the Hopscura folder. It goes back to Obscura's own DNS, unblocks every entry server and removes the app. Your settings and Obscura itself stay."));
  if(Os.Win){var remove=Btn(line,"Remove from this PC…",Uninstall);remove.Margin=new Thickness(0);remove.IsEnabled=!busy;}
 }

 // ---- Backup
 static readonly string[] Switches={"ConnectOnStart","CloseToTray","CheckUpdates","Notifications","RouteMap","HourRanking","Timeline","SpeedCompare","NetworkGuard","SlowSwitch","TrustedOff"};
 static bool Codes(string s,bool required=false){return s==""?!required:Regex.IsMatch(s,@"\A[A-Za-z]{2}(,[A-Za-z]{2}){0,99}\z");}
 // Keeps only known fields with valid values. Null when the profile could not work.
 static Map CleanProfile(Map p){
  var r=Val(p,"relay") as Map;string where=S(p,"where"),countries=S(p,"countries"),exclude=S(p,"exclude"),only=S(r,"only"),deny=S(r,"exclude"),entry=S(r,"id");
  if(!Modes.Contains(where) || r==null || !Codes(countries,where=="Countries" && S(p,"cities")=="") || !ValidCities(S(p,"cities")) || !Codes(exclude,where=="Exclude") || !Codes(only) || !Codes(deny) || (entry!="" && !Regex.IsMatch(entry,EntryPattern)))return null;
  if(!ValidHosts(S(p,"hosts")))return null;
  if(!(Val(p,"privacy") is bool) || !(Val(p,"test") is bool))return null;
  var clean=new Map{{"where",where},{"countries",countries},{"exclude",exclude},{"relay",new Map{{"only",only},{"exclude",deny}}},
   {"privacy",Yes(p,"privacy")},{"test",Yes(p,"test")},{"strict",Yes(p,"strict")},{"separate",Yes(p,"separate")}};
  if(entry!="")((Map)clean["relay"])["id"]=entry;
  if(S(p,"hosts")!="")clean["hosts"]=string.Join(",",HostList(S(p,"hosts")));
  if(S(p,"cities")!="")clean["cities"]=S(p,"cities");
  if(Yes(p,"owned"))clean["owned"]=true;
  var dns=Val(p,"dns") as Map;
  if(dns!=null){
   if(!ValidDns(dns))return null;
   var d=new Map{{"provider",S(dns,"provider")}};
   if(Personal(S(dns,"provider"))){d["id"]=S(dns,"id");d["device"]=S(dns,"device");}
   clean["dns"]=d;
  }
  return clean;
 }
 sealed class Backup {public Map Profiles=new Map(),Settings=new Map();public List<Map> Favourites=new List<Map>();public int Skipped;}
 static Backup ReadBackup(string json){
  var root=Parse(json);
  if(S(root,"app")!="Hopscura" || Num(root,"format")!=1)throw new Exception("This is not a Hopscura backup, or it was made by a newer version.");
  var b=new Backup();
  foreach(var p in Val(root,"profiles") as Map??new Map()){
   var clean=Regex.IsMatch(p.Key,NamePattern) && !Hopscura.Values.Reserved(p.Key) && !Same(p.Key,MineTitle)?CleanProfile(p.Value as Map):null;
   if(clean==null)b.Skipped++;else b.Profiles[p.Key]=clean;
  }
  foreach(var f in Rows(Json.Serialize(Val(root,"favourites")))){
   var row=FavouritesIn(Json.Serialize(new[]{f})).FirstOrDefault();
   if(row==null || b.Favourites.Count>=MostFavourites || b.Favourites.Any(x=>S(x,"id")==S(row,"id"))){b.Skipped++;continue;}
   b.Favourites.Add(row);
  }
  var s=Val(root,"settings") as Map??new Map();
  foreach(var k in Switches)if(S(s,k)=="0" || S(s,k)=="1")b.Settings[k]=S(s,k);
  int n;
  if(int.TryParse(S(s,"SlowPercent"),out n) && n>=0 && n<=300)b.Settings["SlowPercent"]=n.ToString();
  if(int.TryParse(S(s,"SlowExtraMs"),out n) && n>=5 && n<=500)b.Settings["SlowExtraMs"]=n.ToString();
  if(S(s,"Theme").Trim('"')=="light" || S(s,"Theme").Trim('"')=="dark")b.Settings["Theme"]=S(s,"Theme");
  if(int.TryParse(S(s,"TextSize"),out n) && Sizes.Contains(n))b.Settings["TextSize"]=n.ToString();
  if(int.TryParse(S(s,"RotateHours"),out n) && Hours.Contains(n))b.Settings["RotateHours"]=n.ToString();
  string key=S(s,"KeyChange").Trim('"');if(key!="" && KeyTimes.Contains(key))b.Settings["KeyChange"]=key;
  var spread=S(s,"DnsSpread").Trim('"').Split(',');if(spread.Length>=2 && spread.Length<=8 && spread.Distinct().Count()==spread.Length && spread.All(x=>Presets.Any(c=>c.Id==x)))b.Settings["DnsSpread"]=string.Join(",",spread);
  // Kept as the JSON text the app and the monitor read. Checked entry by entry.
  Func<string,int> rows=k=>Rows(S(s,k)).Count;
  if(S(s,"AppProfiles")!=""){var list=AppRules(S(s,"AppProfiles"));b.Skipped+=rows("AppProfiles")-list.Count;b.Settings["AppProfiles"]=Json.Serialize(list);}
  if(S(s,"Schedules")!=""){var list=SchedulesIn(S(s,"Schedules"));b.Skipped+=rows("Schedules")-list.Count;b.Settings["Schedules"]=Json.Serialize(list);}
  if(S(s,"BlockedExits")!=""){var list=BlockedIn(S(s,"BlockedExits"));b.Skipped+=rows("BlockedExits")-list.Count;b.Settings["BlockedExits"]=Json.Serialize(list);}
  if(S(s,"Hotkeys")!="")b.Settings["Hotkeys"]=Json.Serialize(Shortcuts(S(s,"Hotkeys")));
  return b;
 }
 static string BackupText(IEnumerable<KeyValuePair<string,Map>> profiles,List<Map> favourites,Func<string,string> setting){
  var p=new Map();foreach(var x in profiles)p[x.Key]=x.Value;
  var s=new Map();foreach(var k in Switches.Concat(new[]{"SlowPercent","SlowExtraMs","AppProfiles","Schedules","BlockedExits","Hotkeys","Theme","TextSize","RotateHours","KeyChange","DnsSpread"}))if(setting(k)!="")s[k]=setting(k);
  return Json.Serialize(new Map{{"app","Hopscura"},{"format",1},{"profiles",p},{"favourites",favourites},{"settings",s}});
 }
 void Export(){
  var dialog=new SaveFileDialog{FileName="Hopscura-backup.json",Filter="Hopscura backup|*.json",AddExtension=true};
  if(dialog.ShowDialog(window)!=true)return;
  File.WriteAllText(dialog.FileName,BackupText(All().Select(n=>new KeyValuePair<string,Map>(n,Profile(n))),Favourites(),Value));
  Note("Backup saved.");
 }
 void Import(){
  var dialog=new OpenFileDialog{Filter="Hopscura backup|*.json"};
  if(dialog.ShowDialog(window)==true)ImportFrom(dialog.FileName);
 }
 void ImportFrom(string file){
  if(new FileInfo(file).Length>1000000)throw new Exception("This file is too large to be a Hopscura backup.");
  var b=ReadBackup(File.ReadAllText(file));
  var replaced=All().Where(n=>b.Profiles.Keys.Contains(n,StringComparer.OrdinalIgnoreCase)).Select(Shown).ToArray();
  if(!Ask("Import "+b.Profiles.Count+" profiles, "+b.Favourites.Count+" favourites and your settings? Imported rules, schedules and shortcuts replace the ones you have."
   +(replaced.Length>0?"\n\nThis replaces: "+string.Join(", ",replaced):"")+(S(b.Settings,"NetworkGuard")=="1" && Trusted().Count==0?"\n\nNo network is trusted here yet, so Hopscura will connect by itself on every network you join.":"")+(b.Skipped>0?"\n\n"+b.Skipped+" entries are not valid and will be skipped.":""),"Import"))return;
  foreach(var p in b.Profiles){Put(p.Key,Json.Serialize(p.Value));KeepRenames(p.Key,"");}
  var rows=Favourites();rows.AddRange(b.Favourites.Where(f=>!rows.Any(x=>S(x,"id")==S(f,"id"))));
  int over=Math.Max(0,rows.Count-MostFavourites);
  Save("Favourites",rows.Take(MostFavourites).ToList());
  foreach(var s in b.Settings)Registry.SetValue(@"HKEY_CURRENT_USER\"+HK,s.Key,s.Value);
  ReadBunny();ApplyLook();var taken=ApplyShortcuts();
  Open(BackupPage);Note("Backup imported."+(taken.Count>0?" "+string.Join(" and ",taken)+" could not be used, because another program has it.":"")+(over>0?" "+over+" favourites did not fit in the limit of "+MostFavourites+".":""));
 }

 // ---- Diagnostics
 // Only what is listed here goes in: versions, on or off, fixed words and numbers. Never a message, a server, a place or a name.
 static string Plain(Map m,string key,string none="-"){string v=S(m,key);return v==""?none:Regex.IsMatch(v,@"\A[A-Za-z][A-Za-z_ ]{0,29}\z")?v:"other";}
 const string PlaceForm=@"[A-Za-z]{1,80} 0x[0-9a-f]{8}( at [0-9]{1,8}(<[0-9]{1,8}){0,4})?";
 // PlaceOf in src/Engine. A helper from before 1.5.0 wrote the message there, which stays out.
 static string Place(string v){return v==""?"":Regex.IsMatch(v,@"\A"+PlaceForm+@"\z")?v:"yes";}
 // The lines that the helper writes. Anything else, such as the log of an older helper, is left out.
 static List<string> LogLines(string log){
  var form=new Regex(@"\A(Hopscura [0-9.]{1,15}|action [A-Za-z]{1,16}| *[0-9]{1,6}\.[0-9]  [a-z]{1,14}( [A-Za-z]{1,10}=(true|false|-?[0-9.]{1,14}))*( mode=[A-Za-z]{1,14})?( [A-Za-z]{1,10}=true)*|error "+PlaceForm+@")\z");
  var all=log.Split('\n').Select(x=>x.TrimEnd('\r')).Where(x=>form.IsMatch(x)).ToList();
  return all.Skip(Math.Max(0,all.Count-200)).ToList();
 }
 static string DnsSort(string provider){
  switch(provider){case "":return "unknown";case "obscura":case "custom":case "spread":case "oblivious":return provider;case "nextdns":case "controld":return "premium account";}
  return "listed provider";
 }
 static string Report(string versions,Map state,Map policy,Map dns,Map obscura,string kill,bool official,Map last,string log){
  Func<bool,string> on=x=>x?"on":"off";
  var t=new StringBuilder(versions);
  t.AppendLine("Obscura: "+Plain(state,"state","no status")+", "+Plain(state,"transport")+", route "+Plain(state,"route"));
  t.AppendLine("Latency: "+Ms(state,"ms")+", normal "+Ms(state,"baseline")+", limit "+Ms(state,"limit")+", health "+Plain(state,"health")+(S(state,"reason")==""?"":" "+Plain(state,"reason")));
  t.AppendLine("DNS: "+DnsSort(S(dns,"provider"))+", "+Plain(dns,"health")+(Yes(dns,"encrypted")?", encrypted":""));
  t.AppendLine("Strict mode "+on(Yes(policy,"strict"))+", different countries "+on(Yes(policy,"split"))+", entry server countries "+on(S(policy,"only")+S(policy,"exclude")!="")+", entry server "+(S(policy,"relay")==""?"automatic":"chosen"));
  t.AppendLine("Obscura options: "+string.Join(", ",ObscuraRows.Where(x=>Yes(obscura,x[0])).Select(x=>x[1]).DefaultIfEmpty("none on"))+"; official app "+(official?"open":"closed"));
  t.AppendLine("Kill switch: "+kill+(S(state,"killError")==""?"":", with an error"));
  t.AppendLine("Last task: "+Plain(last,"stage","none"));
  if(S(state,"service")!="" || Yes(state,"missing"))t.AppendLine("Obscura's service: "+(Yes(state,"missing")?"missing":"stopped"));
  // Obscura's own error code, such as noNetwork.
  if(S(state,"connectError")!="")t.AppendLine("connectError: "+(Regex.IsMatch(S(state,"connectError"),@"\A[A-Za-z]{1,40}\z")?S(state,"connectError"):"yes"));
  foreach(var k in new[]{"errorAt","networkError","historyError","lanError","autoError"})if(S(state,k)!="")t.AppendLine(k+": "+Place(S(state,k)));
  var lines=LogLines(log);
  t.AppendLine().AppendLine("Last log").Append(lines.Count==0?"None":string.Join(Environment.NewLine,lines));
  return t.ToString();
 }
 string Diagnostics(){

  Version helper=null;try{helper=HelperVersion();}catch{}
  string log="";try{using(var s=new FileStream(F("last-run.log"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite))using(var r=new StreamReader(s))log=r.ReadToEnd();}catch(IOException){}
  return Report("Hopscura "+Assembly.GetExecutingAssembly().GetName().Version.ToString(3)+", helper "+(helper==null?"not installed":helper.ToString())+(ready?"":" (needs setup)")+Environment.NewLine
   +System.Runtime.InteropServices.RuntimeInformation.OSDescription+Environment.NewLine,
   state,policy,Dns,ObscuraNow,KillText(),OfficialOpen,Read("status.json"),log);
 }

 // ---- Notifications: one per problem, when it starts.
 string alerted="";long droppedAt;
 // Obscura also drops for a moment when its own app changes server, so a drop counts after three seconds.
 const int DropWait=3000;
 static string ProblemOf(Map state,bool dropped,string dns){
  bool broken=S(state,"killError")!="";
  return S(state,"killSwitch")=="blocking"?"killswitch":dropped?(broken?"killdrop":"drop"):Yes(state,"pauseFailed")?"pause":broken?"killerror":S(state,"blocked")!=""?"blocked":S(state,"state")=="connected" && S(state,"reason")=="loss"?"loss":dns!=""?"dns":"";
 }
 void Alert(){
  if(!Yes(state,"dropped"))droppedAt=0;else if(droppedAt==0)droppedAt=Now;
  string problem=ProblemOf(state,droppedAt>0 && Now-droppedAt>=DropWait,DnsProblem);
  if(problem==alerted || state.Count==0)return;         // No report is not the same as no problem.
  alerted=problem;
  // Losing the internet, or the protection you turned on, is always worth a message.
  if(problem=="" || (Value("Notifications")!="1" && !problem.StartsWith("kill") && problem!="pause"))return;
  balloonAnswers=false;
  if(problem=="pause"){tray.ShowBalloonTip(8000,"The VPN is still off","The pause is over, but connecting failed ten times. Programs use your normal connection. Click for options.",Forms.ToolTipIcon.Warning);return;}
  if(problem=="drop" || problem=="killdrop"){
   tray.ShowBalloonTip(8000,"The VPN dropped",(problem=="drop"?"":"The kill switch did not start. ")+"Programs use your normal connection until the VPN is back. Click for options.",Forms.ToolTipIcon.Warning);
   return;
  }
  if(problem.StartsWith("kill")){
   bool held=problem=="killswitch";
   tray.ShowBalloonTip(8000,held?"The VPN dropped":"Kill switch is not working",held?"Internet blocked by the kill switch until the VPN is back. Click for options.":S(state,"killError"),Forms.ToolTipIcon.Warning);
   return;
  }
  tray.ShowBalloonTip(8000,problem=="blocked"?"VPN disconnected by strict mode":problem=="loss"?"Connection is losing data":"DNS problem",
   problem=="blocked"?"A hop was in the wrong country. Traffic may be leaving outside the VPN."
   :problem=="loss"?S(state,"failedProbes")+" of the last "+S(state,"probeWindow")+" checks failed on "+S(state,"city")+". Open Hopscura to change exit.":DnsProblem,Forms.ToolTipIcon.Warning);
 }

 // ---- Removal
}
