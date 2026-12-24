using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Forms=System.Windows.Forms;

// Backup, diagnostics, notifications and removal, all reached from Settings.
partial class Desktop {
 void ToolCards(){
  var backup=Box(content);
  Text(backup,"Backup",17,White,true);
  Hint(backup,"Saves your profiles, favourites and settings to a file. Profiles can include your NextDNS or Control D ID. Rules, schedules and shortcuts are included. Account keys, network names and history never are.");
  var line=Line(backup);line.Margin=new Thickness(0,8,0,0);
  Btn(line,"Export…",Export);Btn(line,"Import…",Import);
  var guide=Box(content);
  Text(guide,"Welcome guide",17,White,true);
  Hint(guide,"Goes through the helper, route, DNS and kill switch again.");
  line=Line(guide);line.Margin=new Thickness(0,8,0,0);
  Btn(line,"Open the guide",()=>{step=0;tasks=null;Open(WelcomePage);});
  var help=Box(content);
  Text(help,"Diagnostics",17,White,true);
  Hint(help,"Copies versions, status and the last log for a bug report. Names, IP addresses, IDs, networks, profiles and your entry server are removed. Read it before you share it.");
  line=Line(help);line.Margin=new Thickness(0,8,0,0);
  Btn(line,"Copy diagnostics",()=>{Clipboard.SetText(Diagnostics());Note("Copied. Read it before you share it.");});
  var remove=Box(content);
  Text(remove,"Remove Hopscura",17,White,true);
  Hint(remove,"Turns the kill switch off, restores Obscura's own DNS, unblocks every entry server and removes the background helper. Obscura itself is not changed.");
  line=Line(remove);line.Margin=new Thickness(0,8,0,0);
  Btn(line,"Remove from this PC…",Uninstall).IsEnabled=!busy;
 }

 // ---- Backup
 static readonly string[] Switches={"ConnectOnStart","CloseToTray","CheckUpdates","Notifications","Bunny","RouteMap","HourRanking","Timeline","SpeedCompare","EntryWarning"};
 static bool Codes(string s,bool required=false){return s==""?!required:Regex.IsMatch(s,@"\A[A-Za-z]{2}(,[A-Za-z]{2}){0,99}\z");}
 // Keeps only known fields with valid values. Null when the profile could not work.
 static Map CleanProfile(Map p){
  var r=Val(p,"relay") as Map;string where=S(p,"where"),countries=S(p,"countries"),exclude=S(p,"exclude"),only=S(r,"only"),deny=S(r,"exclude"),entry=S(r,"id");
  if(!Modes.Contains(where) || r==null || !Codes(countries,where=="Countries") || !Codes(exclude,where=="Exclude") || !Codes(only) || !Codes(deny) || (entry!="" && !Regex.IsMatch(entry,EntryPattern)))return null;
  if(!ValidHosts(S(p,"hosts")))return null;
  if(!(Val(p,"privacy") is bool) || !(Val(p,"test") is bool))return null;
  var clean=new Map{{"where",where},{"countries",countries},{"exclude",exclude},{"relay",new Map{{"only",only},{"exclude",deny}}},
   {"privacy",Yes(p,"privacy")},{"test",Yes(p,"test")},{"strict",Yes(p,"strict")},{"separate",Yes(p,"separate")}};
  if(entry!="")((Map)clean["relay"])["id"]=entry;
  if(S(p,"hosts")!="")clean["hosts"]=string.Join(",",HostList(S(p,"hosts")));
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
   var clean=Regex.IsMatch(p.Key,@"\A[a-zA-Z0-9_-]{1,32}\z")?CleanProfile(p.Value as Map):null;
   if(clean==null)b.Skipped++;else b.Profiles[p.Key]=clean;
  }
  foreach(var f in Rows(Json.Serialize(Val(root,"favourites")))){
   if(!Regex.IsMatch(S(f,"id"),@"\A[a-z0-9][a-z0-9-]{2,63}\z") || b.Favourites.Count>=12 || b.Favourites.Any(x=>S(x,"id")==S(f,"id"))){b.Skipped++;continue;}
   var row=new Map{{"id",S(f,"id")}};
   foreach(var k in new[]{"server","city","country"}){var v=S(f,k);row[k]=v.Length>60?v.Substring(0,60):v;}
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
  // Kept as the JSON text the app and the monitor read. Checked entry by entry.
  Func<string,int> rows=k=>Rows(S(s,k)).Count;
  if(S(s,"AppProfiles")!=""){var list=AppRules(S(s,"AppProfiles"));b.Skipped+=rows("AppProfiles")-list.Count;b.Settings["AppProfiles"]=Json.Serialize(list);}
  if(S(s,"Schedules")!=""){var list=SchedulesIn(S(s,"Schedules"));b.Skipped+=rows("Schedules")-list.Count;b.Settings["Schedules"]=Json.Serialize(list);}
  if(S(s,"Hotkeys")!="")b.Settings["Hotkeys"]=Json.Serialize(Shortcuts(S(s,"Hotkeys")));
  return b;
 }
 static string BackupText(IEnumerable<KeyValuePair<string,Map>> profiles,List<Map> favourites,Func<string,string> setting){
  var p=new Map();foreach(var x in profiles)p[x.Key]=x.Value;
  var s=new Map();foreach(var k in Switches.Concat(new[]{"SlowPercent","SlowExtraMs","AppProfiles","Schedules","Hotkeys","Theme","TextSize","RotateHours","KeyChange"}))if(setting(k)!="")s[k]=setting(k);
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
  if(dialog.ShowDialog(window)!=true)return;
  if(new FileInfo(dialog.FileName).Length>1000000)throw new Exception("This file is too large to be a Hopscura backup.");
  var b=ReadBackup(File.ReadAllText(dialog.FileName));
  var replaced=All().Where(n=>b.Profiles.Keys.Contains(n,StringComparer.OrdinalIgnoreCase)).Select(Shown).ToArray();
  if(!Ask("Import "+b.Profiles.Count+" profiles, "+b.Favourites.Count+" favourites and your settings? Imported rules, schedules and shortcuts replace the ones you have."
   +(replaced.Length>0?"\n\nThis replaces: "+string.Join(", ",replaced):"")+(b.Skipped>0?"\n\n"+b.Skipped+" entries are not valid and will be skipped.":""),"Import"))return;
  foreach(var p in b.Profiles)Registry.SetValue(@"HKEY_CURRENT_USER\"+Profiles,p.Key,Json.Serialize(p.Value));
  var rows=Favourites();rows.AddRange(b.Favourites.Where(f=>!rows.Any(x=>S(x,"id")==S(f,"id"))));
  int over=Math.Max(0,rows.Count-12);
  Save("Favourites",rows.Take(12).ToList());
  foreach(var s in b.Settings)Registry.SetValue(@"HKEY_CURRENT_USER\"+HK,s.Key,s.Value);
  ReadBunny();ApplyLook();var taken=ApplyShortcuts();
  Open(BackupPage);Note("Backup imported."+(taken.Count>0?" "+string.Join(" and ",taken)+" could not be used, because another program has it.":"")+(over>0?" "+over+" favourites did not fit in the limit of 12.":""));
 }

 // ---- Diagnostics
 // Removes what could identify the user, their network or their first hop. "own" holds names to look for.
 static string Scrub(string text,IEnumerable<string> own){
  // The transcript header names the user, the PC and the command line, in the language of Windows.
  text=Regex.Replace(text,@"\A\s*\*{10,}.*?\*{10,}\s*","",RegexOptions.Singleline);
  text=Regex.Replace(text,@"\*{10,}.*?(\*{10,}|\z)","",RegexOptions.Singleline);
  text=Regex.Replace(text,@"(?m)^Home country.*$","Home country  [removed]");
  text=Regex.Replace(text,@"(?m)^Obscura's relay race:.*$","Obscura's relay race: [removed]");
  text=Regex.Replace(text,@"(?m)^(Ranking using physical IP region) \S+","$1 [removed]");
  text=Regex.Replace(text,@"\brelay [A-Za-z0-9-]+(?: \([^)\r\n]*\))?","relay [removed]");
  // Entry servers are named like BRU-001. Exits, which stay in, look like nl-ams-wg-006.
  text=Regex.Replace(text,@"\b[A-Z]{3}-[0-9]{3}\b(?: \([^)\r\n]*\))?","[removed]");
  text=Regex.Replace(text,@"(nextdns\.io|controld\.com)/[A-Za-z0-9/-]+","$1/[removed]",RegexOptions.IgnoreCase);
  foreach(var word in own.Where(w=>w!=null && w.Length>2).Distinct().OrderByDescending(w=>w.Length))
   text=Regex.Replace(text,@"(?<![A-Za-z0-9])"+Regex.Escape(word)+@"(?![A-Za-z0-9])","[removed]",RegexOptions.IgnoreCase);
  text=Regex.Replace(text,@"(?i)([A-Z]:\\Users\\)[^\\\r\n""']+","$1[removed]");
  text=Regex.Replace(text,@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}","[email]");
  text=Regex.Replace(text,@"(?<![\d.])\d{1,3}(\.\d{1,3}){3}(?![\d.])","[ip]");
  return Regex.Replace(text,@"(?<![0-9A-Za-z:])(?=[0-9A-Fa-f:]*:[0-9A-Fa-f:]*:)(?=[0-9A-Fa-f:]*(::|(:[0-9A-Fa-f]+){7}))[0-9A-Fa-f:]{3,39}(?![0-9A-Za-z:])","[ip]");
 }
 string Diagnostics(){
  Func<string,string> win=n=>(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion",n,"")??"").ToString();
  Version helper=null;try{helper=HelperVersion(installed);}catch{}
  var t=new StringBuilder();var d=Dns;
  t.AppendLine("Hopscura "+Assembly.GetExecutingAssembly().GetName().Version.ToString(3)+", helper "+(helper==null?"not installed":helper.ToString())+(ready?"":" (needs setup)"));
  t.AppendLine("Windows build "+win("CurrentBuildNumber")+"."+win("UBR")+" "+win("DisplayVersion"));
  t.AppendLine("Obscura: "+S(state,"state","no status")+", "+S(state,"transport","-")+", route "+S(state,"route","-")+", exit "+S(state,"server","-"));
  t.AppendLine("Latency: "+Ms(state,"ms")+", normal "+Ms(state,"baseline")+", limit "+Ms(state,"limit")+", health "+S(state,"health","-")+" "+S(state,"reason"));
  t.AppendLine("DNS: "+S(d,"provider","unknown")+", "+S(d,"health","-")+(Yes(d,"encrypted")?", encrypted":""));
  t.AppendLine("Strict "+(Yes(policy,"strict")?"on":"off")+", different countries "+(Yes(policy,"split")?"on":"off")+", entry server countries "+(S(policy,"only")+S(policy,"exclude")==""?"off":"on")+", entry server "+(S(policy,"relay")==""?"automatic":"chosen"));
  t.AppendLine("Obscura options: "+string.Join(", ",ObscuraRows.Where(x=>Yes(ObscuraNow,x[0])).Select(x=>x[1]).DefaultIfEmpty("none on"))+"; official app "+(OfficialOpen?"open":"closed"));
  t.AppendLine("Kill switch: "+KillText()+(S(state,"killError")==""?"":", "+S(state,"killError")));
  t.AppendLine("Last task: "+S(Read("status.json"),"stage","none")+" "+S(Read("status.json"),"text"));
  foreach(var k in new[]{"text","networkError","historyError","connectError","autoError"})if(S(state,k)!="")t.AppendLine(k+": "+S(state,k));
  string log="";try{using(var s=new FileStream(F("last-run.log"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite))using(var r=new StreamReader(s))log=r.ReadToEnd();}catch(IOException){}
  log=Scrub(log,new string[0]);                         // Drop the header before cutting the log to size.
  if(log.Length>12000)log="…"+log.Substring(log.Length-12000);
  t.AppendLine().AppendLine("Last log").Append(log.Trim()==""?"None":log.Trim());
  var own=new List<string>{Environment.UserName,Environment.MachineName,Environment.UserDomainName,S(state,"network"),S(state,"relay"),S(policy,"relay"),S(d,"id"),S(d,"device"),
   Value("NextDnsProfile"),Value("NextDnsDevice"),Value("ControlDResolver"),Value("ControlDDevice")};
  own.AddRange(Trusted());own.AddRange(AppRules(Value("AppProfiles")).Select(x=>S(x,"app")));
  own.AddRange(Names());own.AddRange(Rows(Value("Networks")).Select(x=>S(x,"network")));
  return Scrub(t.ToString(),own);
 }

 // ---- Notifications: one per problem, when it starts.
 string alerted="";
 void Alert(){
  string problem=Held?"killswitch":S(state,"killError")!=""?"killerror":S(state,"blocked")!=""?"blocked":S(state,"state")=="connected" && S(state,"reason")=="loss"?"loss":DnsProblem!=""?"dns":"";
  if(problem==alerted || state.Count==0)return;         // No report is not the same as no problem.
  alerted=problem;
  // Losing the internet, or the protection you turned on, is always worth a message.
  if(problem=="" || (Value("Notifications")!="1" && !problem.StartsWith("kill")))return;
  balloonAnswers=false;
  if(problem.StartsWith("kill")){
   bool held=problem=="killswitch";
   tray.ShowBalloonTip(8000,held?"The VPN dropped":"Kill switch is not working",held?"The kill switch is blocking the internet until it reconnects. Click for options.":S(state,"killError"),Forms.ToolTipIcon.Warning);
   return;
  }
  tray.ShowBalloonTip(8000,problem=="blocked"?"VPN disconnected by strict mode":problem=="loss"?"Connection is losing data":"DNS problem",
   problem=="blocked"?"A hop was in the wrong country. Traffic may be leaving outside the VPN."
   :problem=="loss"?S(state,"failedProbes")+" of the last "+S(state,"probeWindow")+" checks failed on "+S(state,"city")+". Open Hopscura to find a new exit.":DnsProblem,Forms.ToolTipIcon.Warning);
 }

 // ---- Removal
 void Uninstall(){
  if(preview)return;
  if(busy || installing)throw new Exception("Wait for the current task to finish.");
  var script=Path.Combine(bundle,"uninstall.ps1");
  if(!File.Exists(script))throw new Exception("Keep the plugin folder beside Hopscura.exe.");
  if(!Ask("Remove Hopscura's background helper from this PC?\n\nThis turns off the kill switch, restores Obscura's own DNS, unblocks every entry server and turns off strict mode. Stream Deck keys stop working until you set the helper up again.","Remove",true))return;
  int answer=Choose("Also delete your saved data? This removes your profiles, favourites, linked networks, history and saved DNS keys. It cannot be undone.",true,"Delete it","Keep it");
  if(answer<0)return;
  Elevate("-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+script+"\"",ok=>{
   ready=Current();state=new Map();
   if(!ok){Note("Hopscura was not fully removed. Nothing you saved was deleted. Try again.",true);return;}
   StartWithWindows(false);
   if(answer==0){
    Registry.CurrentUser.DeleteSubKeyTree(HK,false);
    if(Directory.Exists(dir))Directory.Delete(dir,true);
   }
   Open(0);Note("Removed. Remove the plugin in Stream Deck and delete this folder to finish.");
  });
  Note("Removing Hopscura…");
 }
}
