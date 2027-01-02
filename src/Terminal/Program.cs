using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

namespace Hopscura {

static class Program {
 // The options, named as in the versions before 1.6.0. true: a switch.
 static readonly Dictionary<string,bool> Known=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
 static Program(){
  foreach(var x in "Help OwnedOnly RamOnly Daita SeparateCountries StrictCountries CompareRoutes CompareSpeed SpeedTest PrivacyMode ClearRelayFilter History Learned NewExit SameCity NewEntry RankOnly Disconnect Monitor LeakCheck Resume TurnOn BlockLan Status AutoSwitch".Split(' '))Known[x]=true;
  foreach(var x in "Where Action Samples TimeoutMs Top MaxPerCity Rounds PerVisit SpeedMB CountryCode Provider ExcludeProvider BothHops AvoidCountries FirewallAction ProfileName RelayCountries ExcludeRelays EntryServer ExitCountries ExcludeCountries City Pause ExitId DnsAction DnsSpec ObscuraSetting KillSwitch StatusFile LogFile ResultFile CancelFile".Split(' '))Known[x]=false;
 }
 static readonly Dictionary<string,string> given=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
 static string A(string name){string v;return given.TryGetValue(name,out v)?v:"";}
 static bool On(string name){return given.ContainsKey(name);}
 static int Number(string name,int low,int high,int usual){
  if(!On(name))return usual;int n;if(!int.TryParse(A(name),out n) || n<low || n>high)throw new Exception("-"+name+" takes a number from "+low+" to "+high+".");return n;
 }
 // Capitals do not matter. From here on it is spelled as in the list.
 static void OneOf(string name,params string[] allowed){
  if(!On(name))return;string fits=allowed.FirstOrDefault(x=>x.Equals(A(name),StringComparison.OrdinalIgnoreCase));
  if(fits==null)throw new Exception("-"+name+" must be one of: "+string.Join(", ",allowed.Where(x=>x!=""))+".");given[name]=fits;
 }
 static void Read(string[] args){
  for(int i=0;i<args.Length;i++){
   string name=args[i].TrimStart('-');string value=null;int colon=name.IndexOf(':');if(args[i].StartsWith("-") && colon>0){value=name.Substring(colon+1);name=name.Substring(0,colon);}
   if(!args[i].StartsWith("-"))throw new Exception("Unknown: "+args[i]+". See -Help.");
   if(name=="h" || name=="?")name="Help";
   var fits=Known.Keys.Where(k=>k.Equals(name,StringComparison.OrdinalIgnoreCase)).ToList();if(fits.Count==0)fits=Known.Keys.Where(k=>k.StartsWith(name,StringComparison.OrdinalIgnoreCase)).ToList();
   if(fits.Count!=1)throw new Exception("Unknown option: "+args[i]+". See -Help.");
   if(Known[fits[0]]){if(value==null || !value.Trim('$').Equals("false",StringComparison.OrdinalIgnoreCase))given[fits[0]]="1";}
   else{if(value==null){if(++i>=args.Length)throw new Exception("-"+fits[0]+" needs a value.");value=args[i];}given[fits[0]]=value;}
  }
 }
 static bool colours;
 static void Print(string text,string color){
  if(color=="warn" && text!="" && !colours)text="Warning: "+text;
  if(!colours){Console.WriteLine(text);return;}
  Console.ForegroundColor=color=="good"?ConsoleColor.Green:color=="bad"?ConsoleColor.Red:color=="warn"?ConsoleColor.Yellow:color=="head"?ConsoleColor.Cyan:ConsoleColor.Gray;Console.WriteLine(text);Console.ResetColor();
 }
 static string Ask(string prompt){Console.Write(prompt+": ");return (Console.ReadLine()??"Q").Trim();}
 static bool Yes(string prompt){return Ask(prompt+" [Y/N]").Equals("Y",StringComparison.OrdinalIgnoreCase);}

 static int AskSetup(){
  if(!Os.Win)return 1;
  try{using(var p=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath,"--setup"){UseShellExecute=true,Verb="runas",WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden})){p.WaitForExit();return p.ExitCode;}}
  catch(System.ComponentModel.Win32Exception){return 1223;}                   // The person said no.
 }
 static int Main(string[] args){
  try{return Start(args);}
  catch(Exception x) when(x is IOException || x is UnauthorizedAccessException){Console.Error.WriteLine("Hopscura cannot use its files. "+x.Message);return 1;}
  catch(Exception x){Console.Error.WriteLine("Hopscura stopped: "+Engine.PlaceOf(x));return 1;}
 }
 static int Start(string[] args){
  try{Console.OutputEncoding=new UTF8Encoding(false);}catch(Exception){}
  colours=!Console.IsOutputRedirected;string first=args.Length>0?args[0]:"";
  // ---- What the app, the tasks and the services start
  if(first=="--job" || first=="--monitor")Import.Once();
  if(first=="--job")return Job.Run(new Engine());
  if(first=="--monitor")return Watch();
  if(first=="--dns-service")return Dns();
  var e=new Engine{Out=Print};
  if(first=="--ask-setup")return AskSetup();                                   // The Stream Deck plugin, which cannot ask Windows itself
  if(first=="--setup" || first=="--remove"){
   if(!Os.Win){Print("On Linux, run sudo ./install.sh"+(first=="--remove"?" remove":"")+" in Hopscura's folder.","bad");return 1;}
   try{if(first=="--setup")WindowsSetup.Install(e);else WindowsSetup.Remove(e);return 0;}catch(Exception x){Print(x.Message,"bad");return 1;}
  }
  try{Read(args);}catch(Exception x){Print(x.Message,"bad");return 1;}
  if(On("Help")){Help();return 0;}
  if(Os.Linux && Environment.UserName=="root"){Print("Run Hopscura as yourself, without sudo. It asks for your password when it needs it.","bad");return 1;}
  // Obscura on Windows only listens to an administrator. Windows asks once, and the rest happens in the new window.
  if(Os.Win && !Places.Elevated && !On("RankOnly") && !On("History") && !On("LeakCheck") && Platform.Here.ObscuraInstalled()){
   Print("Asking Windows for Administrator rights (needed to control Obscura)...","");
   try{
    var how=new ProcessStartInfo(Environment.ProcessPath){UseShellExecute=true,Verb="runas"};foreach(var a in args)how.ArgumentList.Add(a);
    using(var p=Process.Start(how)){p.WaitForExit();return p.ExitCode;}
   }catch(System.ComponentModel.Win32Exception){Print("Administrator rights were not granted. Continuing with ranking only.","warn");given["RankOnly"]="1";}
  }
  Import.Once();e.StatusFile=A("StatusFile");e.LogFile=A("LogFile");e.CancelFile=A("CancelFile");e.ResultFile=A("ResultFile");
  // Ctrl+C stops at the next step, and a test then puts the earlier connection back.
  string stop=Path.Combine(Path.GetTempPath(),"hopscura-"+Guid.NewGuid().ToString("N"));bool own=e.CancelFile=="";
  if(own)e.CancelFile=stop;Console.CancelKeyPress+=(o,c)=>{if(own && !File.Exists(stop)){c.Cancel=true;File.WriteAllText(stop,"");}};
  try{return Work(e);}
  catch(OperationCanceledException){e.SayCancelled();return 2;}
  catch(Exception x){e.Status("error",("text",x.Message));Print(x.Message,"bad");return 1;}
  finally{try{File.Delete(stop);}catch(IOException){}}
 }
 static int Watch(){
  Files.Hold(Places.Data);FileStream only;try{only=new FileStream(Path.Combine(Places.Data,"monitor.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}catch(IOException){return 0;}
  using(only)new Engine{StatusFile=Path.Combine(Places.Data,"state.json"),HeartbeatFile=Path.Combine(Places.Data,"heartbeat")}.Monitor();return 0;
 }
 static int Dns(){
  try{
   if(Os.Linux){LinuxDns.Serve(Platform.Here);return 0;}
   if(!Os.Win || !Places.Elevated)return 1;new DnsKeeper(new Engine(),new WinDns(),new RealProxy()).Run();return 0;
  }catch(Exception x){Console.Error.WriteLine(Engine.PlaceOf(x));return 1;}
 }
 static void Help(){
  string n=Os.Win?"hopscura-engine":"hopscura";
  Console.WriteLine("Hopscura for the terminal\n\n  "+n+"                              the menu\n  "+n+" -Status                      the connection now\n  "+n+" -Where International         rank exits outside your country (Local: inside it)\n  "+n+" -Where International -Action 1    and connect to the best one\n"
   +"  "+n+" -ExitCountries NL,BE -Where International -Action 1\n  "+n+" -BothHops Abroad -CompareRoutes   compare three routes and keep the best\n  "+n+" -ProfileName Travel          connect with a saved profile\n  "+n+" -NewExit, -SameCity or -NewEntry  move to another server\n"
   +"  "+n+" -LeakCheck                   check the exit, DNS and IPv6\n  "+n+" -SpeedTest                   latency, download and upload of this exit\n  "+n+" -DnsAction pause             or resume, or speed to compare providers\n"
   +"  "+n+" -City Amsterdam              connect to a fast server in a city\n  "+n+" -Pause 15                    disconnect for 15 minutes. -Resume ends it\n  "+n+" -Disconnect\n\nAll options: "+string.Join(" ",Known.Keys.OrderBy(k=>k).Select(k=>"-"+k)));
 }

 // move: away from the exit in use, as with -NewExit.
 static Route FromOptions(Engine e,bool move=false){
  var r=new Route{Rules=e.NextRules(),Samples=Number("Samples",3,15,5),TimeoutMs=Number("TimeoutMs",200,5000,1000),Top=Number("Top",1,10,5),MaxPerCity=Number("MaxPerCity",0,20,2),Rounds=Number("Rounds",1,6,3),PerVisit=Number("PerVisit",2,10,4),SpeedMB=Number("SpeedMB",0,200,25)};
  OneOf("Where","","Local","International");OneOf("BothHops","","Abroad","Exclude");
  r.Where=A("Where");r.Pick=A("Action");r.Owned=On("OwnedOnly");r.OnlyHosts=Net.Hosts(A("Provider"));r.Hosts=Net.Hosts(A("ExcludeProvider"));r.BothHops=A("BothHops");r.Avoid=A("AvoidCountries");r.Separate=On("SeparateCountries");r.Strict=On("StrictCountries");
  r.Compare=On("CompareRoutes");r.CompareSpeed=On("CompareSpeed");r.Privacy=On("PrivacyMode");r.EntryServer=A("EntryServer");r.ClearRules=On("ClearRelayFilter");r.Learned=On("Learned");r.NewExit=move || On("NewExit");r.SameCity=On("SameCity");r.RankOnly=On("RankOnly");
  r.Include=Countries.Set(A("ExitCountries"),"-ExitCountries");r.Exclude=Countries.Set(A("ExcludeCountries"),"-ExcludeCountries");
  if(On("City")){
   foreach(var x in new[]{"ProfileName","ExitId","ExitCountries","BothHops","SameCity"})if(On(x))throw new Exception("-City cannot be used with -"+x+".");
   r.Cities=e.CityCodes(A("City"));r.Where="International";if(r.Pick=="" && !r.RankOnly && !r.Compare)r.Pick="1";
  }
  if(On("CountryCode")){var c=Countries.Of(A("CountryCode"));if(c==null)throw new Exception("Unknown country. Use -CountryCode with a two-letter country code, e.g. -CountryCode US.");r.HomeCode=c.TwoLetterISORegionName;r.HomeSet=true;}
  else{Job.Home(r);if(r.HomeCode=="")throw new Exception("Could not work out your country. Run again with -CountryCode, e.g. -CountryCode US.");}
  if(On("ProfileName"))return e.UseProfile(A("ProfileName"),r);
  // By itself it moves like Change exit in the app: within the profile that is in use.
  if(r.NewExit && r.Where=="" && !r.SameCity && !r.Compare && !On("ExitId")){
   ObscuraState now=null;if(!r.RankOnly){now=e.State();if(!now.On)throw new Exception("Connect first. Then Hopscura can move to another exit.");}
   bool own=r.Include.Count>0 || r.Exclude.Count>0 || r.BothHops!="" || r.Separate || r.Strict || r.ClearRules || On("RelayCountries") || On("ExcludeRelays") || On("EntryServer");
   string profile=own || now==null?"":e.UsedProfile(now);if(profile!="")return e.UseProfile(profile,r);
   r.Where="International";if(r.Pick=="")r.Pick="1";
  }
  Job.Prepare(e,r,A("RelayCountries"),A("ExcludeRelays"),On("ExitId"));return r;
 }
 static int Work(Engine e){
  var p=e.P;
  if(On("History")){Sessions(e);return 0;}
  if(On("Disconnect")){e.Disconnect();return 0;}
  if(On("Pause")){
   int minutes=Number("Pause",1,1440,15);e.Disconnect(minutes);
   if(e.Watched())Print("Hopscura connects again at "+p.Now.AddMinutes(minutes).ToString("HH:mm")+".","");
   else Print("Nothing connects again by itself now. Open the Hopscura app"+(Os.Win?" or Stream Deck":"")+" before the pause ends, or use -Resume.","warn");
   return 0;
  }
  if(On("Resume")){e.EndPause();return 0;}
  // Before anything that needs Obscura or a connection: turning it off must always work.
  if(On("KillSwitch")){OneOf("KillSwitch","on","off","status","test");e.KillSwitch(A("KillSwitch").ToLowerInvariant(),!On("BlockLan"));return 0;}
  if(On("DnsAction")){
   OneOf("DnsAction","set","custom","pause","resume","blocking","speed");string spec=A("DnsSpec");if(spec.Length>4000)throw new Exception("The DNS request is too long.");
   if(spec!="" && spec[0]!='{')try{spec=Encoding.UTF8.GetString(Convert.FromBase64String(spec));}catch(FormatException){spec="";}
   if(A("DnsSpec")!="" && Js.Object(spec)==null)throw new Exception("-DnsSpec takes JSON, such as {\"provider\":\"quad9\"}.");
   e.DnsAction(A("DnsAction").ToLowerInvariant(),Js.Parse(spec));return 0;
  }
  if(On("ObscuraSetting")){e.Setting(A("ObscuraSetting"),On("TurnOn"));return 0;}
  if(On("FirewallAction")){e.Firewall(A("FirewallAction").ToLowerInvariant());return 0;}
  if(On("Status")){ShowStatus(e);return 0;}
  if(On("Monitor")){
   // A profile brings its own region. The exit in use is the slow one, so it is left out.
   e.State();if(On("AutoSwitch")){OneOf("Where","","Local","International");FromOptions(e);e.WhenSlow=()=>{var to=FromOptions(e,true);e.RankAndAct(to,to.Where.Equals("Local",StringComparison.OrdinalIgnoreCase),"1");};}
   Follow(e);return 0;
  }
  if(On("SpeedTest")){e.SpeedTest();return 0;}
  if(On("LeakCheck")){e.LeakCheck(false);return 0;}
  if(On("NewEntry")){e.Status("start");e.NewEntry();return 0;}
  if(On("Daita"))Print("-Daita no longer filters. DAITA needs Mullvad's own app, so an exit that supports it gives no extra protection through Obscura.","warn");
  if(On("RamOnly"))Print("-RamOnly no longer filters. When this version was made, all of Mullvad's servers ran from RAM.","warn");
  var r=FromOptions(e);bool rules=On("RelayCountries") || On("ExcludeRelays") || On("EntryServer");
  if(r.ClearRules && !On("ProfileName") && r.Where=="" && !On("ExitId") && !r.RankOnly){e.SetRules(new Rules());Print("Entry server rules cleared.","good");return 0;}
  Print("Home country  "+Countries.Name(r.HomeCode)+" ("+r.HomeCode+")  |  "+(r.HomeSet?"set with -CountryCode":Os.Win?"from Windows region settings":r.HomeGuessed?"from your language, because your time zone has no country":"from your time zone")+". Use -CountryCode to override.","head");
  if(On("ExitId")){if(r.BothHops!="")r=e.UseBothHops(r);e.Status("start");e.CheckCancel();e.StartService();e.ConnectById(r,A("ExitId"));return 0;}
  if(r.BothHops!="" && r.Where==""){r.Where="International";if(r.Pick=="")r.Pick="1";}
  if((r.SameCity || r.Compare) && r.Where=="")r.Where="International";
  e.AskPick=best=>Console.IsInputRedirected?"":Pick(best);
  if(r.Where!=""){e.Status("start");e.RankAndAct(r,r.Where.Equals("Local",StringComparison.OrdinalIgnoreCase),r.Pick);return 0;}
  // Only rules were given: apply them, and keep the connection.
  if(rules && !Console.IsInputRedirected || rules){e.SetRules(r.Rules);return 0;}
  Menu(e,r);return 0;
 }
 static string Pick(List<Ranked> best){string c=Ask("[1-"+best.Count+"] Connect to that exit   [T] Test all "+best.Count+" through Obscura and connect to the best   [Enter] Back");return c=="Q"?"":c;}
 static void ShowStatus(Engine e){
  var s=e.State();Print("Obscura: "+s,"");if(!s.On)return;
  Print("Route: "+e.SavedRules().Verdict(s,e.Machine.Text("ExpectedExit"))+" | "+s.EntryCountry+" -> "+s.ExitCountry,"");var h=e.HostsOf(s.EntryId,s.Server);
  if(h.Entry!="" && h.Entry==h.Exit)Print(h.Entry+" hosts both servers, so one company could see both ends. Avoid it with [3].","warn");
  if(h.Owned!=null)Print("Exit server: "+(h.Owned==true?"owned by Mullvad":"rented by Mullvad")+(h.Exit==""?"":", hosted by "+h.Exit)+(h.Ram==true?", RAM-only":""),"");
 }
 static void Follow(Engine e){Print("Watching Obscura. Latency through the tunnel every 20 s. Ctrl+C to stop.","head");e.KeepWatching=()=>!File.Exists(e.CancelFile);e.Monitor();try{File.Delete(e.CancelFile);}catch(IOException){}}
 static string DnsText(Engine e){
  var i=e.D.Info();string health=i.S("health"),text=i.S("name")+(i.S("id")==""?"":" "+i.S("id")),via=i.S("via");
  if(i.S("provider")=="obscura"){if(health=="waiting")return Os.Win?"Windows default (Obscura disconnected)":"the DNS of your network (Obscura disconnected)";if(i.S("servers").StartsWith("100.64.0."))text="Obscura with content blocking";}
  else if(i.Is("encrypted"))text+=", encrypted"+(via=="quic"?" over QUIC":via=="tls"?" over TLS":via=="windows"?" by Windows":"");
  string state=health=="ok" || health=="checking"?"active":health=="waiting"?"applies on connect":health=="applying"?"re-applying":health=="paused"?"filter paused until "+DateTimeOffset.FromUnixTimeMilliseconds(i.L("pausedUntil")).LocalDateTime.ToString("HH:mm"):health=="failing"?"NOT ANSWERING":"its service has stopped, set it again";
  return text+"  ["+state+"]"+(i.S("note")==""?"":"  servers: "+i.S("note"));
 }
 static void Sessions(Engine e){
  var db=Js.Object(Files.TryRead(Path.Combine(e.Data,"sessions.json")));if(db==null){Print("No sessions recorded yet. The Stream Deck plugin records them.","");return;}
  foreach(var r in db.Rows("active").Concat(db.Rows("history"))){
   var from=DateTimeOffset.FromUnixTimeMilliseconds(r.L("start")).LocalDateTime;long until=r.L("end")>0?r.L("end"):r.L("seen");var took=TimeSpan.FromMilliseconds(until-r.L("start"));
   Print(from.ToString("dd MMM yyyy HH:mm",CultureInfo.InvariantCulture)+"  "+(int)took.TotalHours+"h "+took.Minutes+"m  "+r.S("exit")+"  "+(r.L("end")>0?r.S("reason"):"Last observed"),"head");
  }
 }
 static void Measured(Engine e){
  foreach(var kind in new[]{"Benchmarks","Latency"}){
   Print(kind,"head");foreach(var x in kind=="Benchmarks"?e.User.Rows("Benchmarks").Take(20):e.RouteSamples(20))Print("  "+DateTimeOffset.FromUnixTimeMilliseconds(x.L("time")).LocalDateTime.ToString("dd MMM HH:mm",CultureInfo.InvariantCulture)+"  "+x.S("relay").PadRight(9)+x.S("exit").PadRight(18)+(x.S("ms")==""?"-":x.S("ms")+" ms").PadRight(10)+x.S("failed")+"/"+x.S("attempts")+" failed","");
  }
 }

 // ---- The menu
 static void Menu(Engine e,Route start){
  var r=start;bool own=false;                             // own: D or G was used, so these two no longer come from the saved rules.
  while(true){
   if(e.CancelFile!="" && File.Exists(e.CancelFile))File.Delete(e.CancelFile);
   bool control=!r.RankOnly && e.P.MayControl();ObscuraState s=null;string land=Countries.Name(r.HomeCode);Print("","");Print("==================== HOPSCURA ====================","head");
   if(control){
    try{s=e.State();ShowStatus(e);}catch(Exception x){Print("Obscura: "+x.Message,"warn");}
    var now=e.SavedRules();Print("Entry server rules | allow: "+now.Only+" | exclude: "+now.Exclude+(now.Entry==""?"":" | entry server: "+now.Entry)+(now.Skip==""?"":" | skipped for now: "+now.Skip),"");
    Print("[R] Set entry server rules   [C] Clear them   [F] Check them   [S] Save profile   [P] Connect profile   [N] Profile for this network","");
    try{Print("DNS: "+DnsText(e),"");}catch(Exception x){Print("DNS: "+x.Message,"warn");}
   }else{string why="Obscura: not installed (ranking only)";if(e.P.ObscuraInstalled())try{e.State();}catch(Exception x){why="Ranking only. "+x.Message;}Print(why,"warn");}
   string label=r.Privacy?"Privacy Mode shortlist":"Fastest exits";var f=new List<string>();if(r.Owned)f.Add("Mullvad-owned");if(r.OnlyHosts.Count>0)f.Add("host "+string.Join(",",r.OnlyHosts));if(r.Hosts.Count>0)f.Add("not at "+string.Join(", ",r.Hosts));f.Add("max "+(r.MaxPerCity==0?"unlimited":r.MaxPerCity.ToString())+" per city");
   Print("[1] "+label+" in "+land,"");Print("[2] "+label+" outside "+land,"");Print("[3] Server filters: "+string.Join(", ",f),"");Print("[M] Privacy Mode (no direct pings): "+r.Privacy,"");
   if(control){
    Print("[4] DNS: Control D, NextDNS, Quad9 and others, custom, pause","");Print("[5] Obscura settings: content blocking, experimental features","");Print("[6] Connect / disconnect","");
    if(s!=null && s.On)Print("[Y] Other server in "+s.ExitCity+"   [E] Change entry   [T] Speed test","");
    Print("[A] Connect both hops outside "+land+"   [X] Connect excluding countries on both hops","");Print("[D] Different countries: "+r.Separate+"   [G] Strict mode (disconnect on a wrong country): "+r.Strict,"");Print("[B] Benchmark top three and connect   [H] Route history","");
    Print("[8] Watch the connection: latency through the tunnel every 20 s, Ctrl+C to stop","");if(!e.P.OwnKillSwitch)Print("[K] Kill switch: "+e.KillState(s==null?"":s.State),"");
   }
   Print("[7] Leak check: do traffic and DNS go through the VPN?","");string c=Ask("[Q] Quit").ToUpperInvariant();if(c=="Q")return;
   if(!control && !new[]{"1","2","3","7","M",""}.Contains(c)){Print("That needs Obscura.","warn");continue;}
   // Each connection starts from the saved rules. Servers skipped for one connection do not stay skipped.
   // After D or G the person's own rules stay, without the country that the last connection added. They are written again either way.
   Func<Route> fresh=()=>{var x=r.Copy();x.Rules=r.ClearRules?new Rules():own?e.NextRules().Base():e.NextRules();x.ClearRules|=own;x.InheritedCountry="";return x;};
   try{
    switch(c){
     case "1":e.RankAndAct(fresh(),true,"");break;
     case "2":e.RankAndAct(fresh(),false,"");break;
     case "3":Filters(r);break;
     case "4":DnsMenu(e);break;
     case "5":SettingsMenu(e);break;
     case "6":e.StartService();if(e.State().State=="disconnected")e.ConnectLast();else e.Disconnect();break;
     case "7":e.LeakCheck(false);break;
     case "8":Follow(e);break;
     case "M":r.Privacy=!r.Privacy;break;
     case "D":r.Separate=!r.Separate;own=true;break;
     case "G":r.Strict=!r.Strict;own=true;break;
     case "Y":{var x=fresh();x.SameCity=true;e.RankAndAct(x,false,"1");break;}
     case "E":e.NewEntry();break;
     case "T":e.SpeedTest();break;
     case "B":{var x=fresh();x.Compare=true;e.RankAndAct(x,false,"T");break;}
     case "H":Measured(e);break;
     case "K":if(e.P.OwnKillSwitch)break;if(e.KillWanted().On)e.KillSwitch("off");else e.KillSwitch("on",!Ask("Keep printers and other devices on your network working? [Y/N]").Equals("N",StringComparison.OrdinalIgnoreCase));break;
     case "A":case "X":{var x=fresh();x.BothHops=c=="A"?"Abroad":"Exclude";x.Avoid=c=="X"?Ask("Exclude from both hops (e.g. GB,US)"):"";e.RankAndAct(x,false,"1");break;}
     case "R":{var n=Rules.Make(Ask("Allow only entry servers in these countries (DE,NL or blank)"),Ask("Never enter through these countries (GB,US or blank)"),Ask("Only this entry server (e.g. BRU-001, or blank)"));if(!n.Limits)throw new Exception("Use C to clear the rules.");e.SetRules(n);break;}
     case "C":e.SetRules(new Rules());r.Separate=r.Strict=r.ClearRules=own=false;break;
     case "F":e.Firewall("inspect");break;
     case "S":SaveProfile(e,r);break;
     case "N":NetworkProfile(e);break;
     case "P":{
      var names=e.Profiles.Names();if(names.Length==0)throw new Exception("Save a profile with S first.");Print("Profiles: "+string.Join(", ",names),"");string n=Ask("Connect profile (replaces the entry server rules)");
      if(n!=""){var x=e.UseProfile(n,new Route{HomeCode=r.HomeCode,HomeGuessed=r.HomeGuessed,HomeSet=r.HomeSet,MaxPerCity=r.MaxPerCity,Top=r.Top,Samples=r.Samples});e.RankAndAct(x,x.Where=="Local",x.Pick);}break;}
    }
   }catch(OperationCanceledException){e.SayCancelled();}catch(Exception x){Print(x.Message,"warn");}
  }
 }
 static void Filters(Route r){
  Print("[1] Mullvad-owned servers only   [2] Hosting company   [3] Max per city   [4] Clear all","");
  switch(Ask("Choose")){
   case "1":r.Owned=!r.Owned;break;
   case "2":Print("Mullvad's hosting companies: "+string.Join(", ",Net.HostNames),"");var keep=Net.Hosts(Ask("Only these, e.g. M247,xtom (Enter for any)"));var never=Net.Hosts(Ask("Never these, e.g. DataPacket (Enter for none)"));r.OnlyHosts=keep;r.Hosts=never;break;
   case "3":int n;if(int.TryParse(Ask("Max exits per city (0 = no limit)"),out n) && n>=0 && n<=999)r.MaxPerCity=n;break;
   case "4":r.Owned=false;r.OnlyHosts=new List<string>();r.Hosts=new List<string>();r.MaxPerCity=2;break;
  }
 }
 static void NetworkProfile(Engine e){
  string network=e.P.NetworkName();if(string.IsNullOrEmpty(network))throw new Exception("No network found.");
  var all=e.User.Rows("Networks").Where(x=>x.S("network")!=network).Select(x=>(JsonObject)x.DeepClone()).ToList();string now=e.User.Rows("Networks").FirstOrDefault(x=>x.S("network")==network).S("profile");
  Print("Profiles: "+string.Join(", ",e.Profiles.Names()),"");string name=Ask("Connect with this profile on "+network+" (Enter for none"+(now==""?"":", now "+now)+")");
  if(name!=""){if(!Regex.IsMatch(name,Engine.ProfilePattern) || !e.Profiles.Has(name))throw new Exception("There is no profile with that name.");all.Add(Js.Make(("network",network),("profile",name)));}
  e.User.Set("Networks",Js.Of(all));Print(name==""?"This network has no profile now.":"The background helper connects with "+name+" on this network.","good");
 }
 static void SaveProfile(Engine e,Route r){
  string name=Ask("Profile name (letters, digits, underscores, dashes or single spaces)");if(!Regex.IsMatch(name,Engine.ProfilePattern))throw new Exception("Invalid name.");if(name.Equals("My settings",StringComparison.OrdinalIgnoreCase))throw new Exception("The app uses that name. Choose another.");if(Values.Reserved(name))throw new Exception("Windows keeps the name "+name+" for itself. Choose another.");
  if(e.Profiles.Has(name) && !Yes("Overwrite this profile?"))return;
  string mode=Ask("Exit selection: Local, International, Countries, Abroad (both hops) or Exclude (both hops). Private fills in everything for maximum privacy");
  if(mode.Equals("Private",StringComparison.OrdinalIgnoreCase)){
   if(r.HomeGuessed)throw new Exception("Your time zone does not say which country you are in. Set it to a city in your country and start Hopscura again, or use -CountryCode.");
   var made=Engine.PrivateProfile(r.HomeCode);e.Profiles.Set(name,made);Print("Saved "+name+". Exits in "+made.S("countries")+", entry servers in "+made.O("relay").S("only")+". Applying it replaces the entry server rules.","good");return;
  }
  mode=new[]{"Local","International","Countries","Abroad","Exclude"}.FirstOrDefault(m=>m.Equals(mode,StringComparison.OrdinalIgnoreCase));if(mode==null)throw new Exception("Unknown exit selection.");
  string only=mode=="Countries"?string.Join(",",Countries.Set(Ask("Exit countries (DE,NL)"),"Exits")):"",exclude;Rules rules;if(mode=="Countries" && only=="")throw new Exception("Enter exit countries.");
  if(mode=="Abroad" || mode=="Exclude"){exclude=Ask("Exclude from both hops (Abroad also excludes your home country)");rules=Rules.Make("",exclude);exclude=rules.Exclude;if(mode=="Exclude" && exclude=="")throw new Exception("Enter countries to exclude.");}
  else{exclude=string.Join(",",Countries.Set(Ask("Exclude exits (optional)"),"Excluded exits"));rules=Rules.Make(Ask("Allow only entry servers in these countries (blank for any)"),Ask("Never enter through these countries (optional)"));}
  string entry=Rules.Make("","",Ask("Entry server, e.g. BRU-001 (blank lets Obscura pick the fastest)")).Entry;var relay=Js.Make(("only",rules.Only),("exclude",rules.Exclude));if(entry!="")relay["id"]=entry;
  string hosts=string.Join(",",Net.Hosts(Ask("Never exit at these hosting companies, e.g. DataPacket (optional)")));bool owned=Yes("Exit only at servers Mullvad owns, not rented ones?");
  var o=Js.Make(("where",mode),("countries",only),("exclude",exclude),("relay",relay),("privacy",Yes("Privacy Mode: choose an exit without pinging servers directly?")),("test",Yes("Test shortlisted exits through the tunnel before choosing?")),
   ("separate",Yes("Require different countries on each hop?")),("strict",Yes("Strict mode: disconnect if a hop ends up in the wrong country?")));
  if(hosts!="")o["hosts"]=hosts;if(owned)o["owned"]=true;
  var d=e.D.Info();
  if(Yes("Use the DNS now in use ("+d.S("name")+") with this profile? N keeps whatever is set.")){if(d.S("provider")=="network")throw new Exception("A profile cannot use DNS outside the VPN.");o["dns"]=Js.Make(("provider",d.S("provider")),("id",d.S("id")),("device",d.S("device").Replace("--"," ")));}
  e.Profiles.Set(name,o);Print("Saved "+name+". Applying a profile replaces the entry server rules.","good");
 }
 static void DnsMenu(Engine e){
  while(true){
   Print("","");Print("DNS  |  now: "+DnsText(e),"head");
   Print("[1] A provider without an account   [2] NextDNS, your own profile   [3] Control D, your own profile   [4] Custom servers","");
   Print("[5] Spread: each website sticks to one of several providers   [6] Hide my IP address: Oblivious DNS   [7] Obscura default"+(Os.Win?"   [8] My network's DNS, outside the VPN":""),"");
   Print("[P] Pause or resume the DNS filter   [S] Speed test   [T] Test the DNS now in use   [F] Forget saved IDs","");string c=Ask("[Enter] Back").ToUpperInvariant();if(c=="" || c=="Q")return;
   try{
    Action<JsonNode> set=x=>e.DnsAction("set",x);
    switch(c){
     case "1":case "5":
      for(int i=0;i<DnsList.Listed.Length;i++)Print("  ["+(i+1).ToString().PadLeft(2)+"] "+DnsList.Of(DnsList.Listed[i]).Name,"");
      var picks=Regex.Split(Ask(c=="1"?"Provider number (Enter to go back)":"Numbers of 2 to 8 providers, comma separated (Enter for the usual ones)"),"[,; ]+").Where(x=>x!="").Select(x=>{int n;if(!int.TryParse(x,out n) || n<1 || n>DnsList.Listed.Length)throw new Exception("Enter numbers from the list.");return DnsList.Listed[n-1];}).ToList();
      if(c=="1"){if(picks.Count==1)set(Js.Make(("provider",picks[0])));}else set(picks.Count==0?Js.Make(("provider","spread")):Js.Make(("provider","spread"),("providers",string.Join(",",picks))));break;
     case "2":case "3":string id=Ask(c=="2"?"NextDNS profile ID (Enter for the saved one)":"Control D resolver ID (Enter for the saved one)");set(Js.Make(("provider",c=="2"?"nextdns":"controld"),("id",id),("device",id==""?"":Ask("Device name for its logs (optional)"))));break;
     case "4":e.DnsAction("custom",Js.Make(("servers",Regex.Split(Ask("DNS server IP addresses, comma separated"),"[,; ]+").Where(x=>x!="")),("template",Ask(Os.Win?"DNS over HTTPS address, e.g. https://dns.quad9.net/dns-query (Enter for plain DNS)":"DNS over TLS name, e.g. dns.quad9.net (Enter for plain DNS inside the VPN)"))));break;
     case "6":set(Js.Make(("provider","oblivious")));break;
     case "7":set(Js.Make(("provider","obscura")));break;
     case "8":if(Os.Win){Print("Lookups will go to your router outside the VPN. The DNS provider sees your home IP address, not the VPN exit.","warn");if(Ask("Type YES to use it")=="YES")set(Js.Make(("provider","network")));}break;
     case "P":e.DnsAction(e.D.Info().S("health")=="paused"?"resume":"pause",null);break;
     case "S":e.DnsAction("speed",null);break;
     case "T":Print(e.D.Works()?"Lookups work (example.com resolved).":"Lookups failed.",e.D.Works()?"good":"warn");break;
     case "F":e.User.Delete("NextDnsProfile","NextDnsDevice","ControlDResolver","ControlDDevice");Print("Saved IDs forgotten. Active DNS is unchanged.","good");break;
    }
   }catch(OperationCanceledException){e.SayCancelled();}catch(Exception x){Print(x.Message,"warn");}
  }
 }
 static void SettingsMenu(Engine e){
  var blocks=new[]{"ad:Ads","tracker:Trackers","malware:Malware","adult:Adult","gambling:Gambling","socialMedia:Social media"};var flags=new[]{"tcp:TCP fallback instead of QUIC (for networks that block UDP)","quantum:Post-quantum tunnel","padding:QUIC frame padding","smallMtu:Small packet size (MTU)"};
  while(true){
   var status=e.ObscuraStatus();var o=e.ObscuraOptions(status);var on=status.O("dnsContentBlock");Print("","");Print("OBSCURA SETTINGS","head");int i=0;
   foreach(var b in blocks)Print("  ["+(++i)+"] Block "+b.Split(':')[1].PadRight(40)+(on.Is(b.Split(':')[0])?"On":"Off"),"");foreach(var f in flags)Print("  ["+(++i)+"] "+f.Split(':')[1].PadRight(60)+(o.Is(f.Split(':')[0])?"On":"Off"),"");
   Print("  [A] Connect when Obscura "+(Os.Win?"opens":"starts")+": "+(o.Is("autoConnect")?"On":"Off")+"   [K] New WireGuard key   [W] New key by itself: "+(e.User.Text("KeyChange")==""?"by Obscura":e.User.Text("KeyChange"))+"   [L] Local networks: "+(o.Is("lan")?"On":"Off")+"   [R] Reconnect","");
   string c=Ask("[Enter] Back").ToUpperInvariant();if(c=="" || c=="Q")return;int n;
   try{
    if(int.TryParse(c,out n) && n>=1 && n<=6){var v=new JsonObject();foreach(var b in blocks){string k=b.Split(':')[0];v[k]=on.Is(k)!=(b==blocks[n-1]);}e.Blocking(v);}
    else if(n>=7 && n<=10){string k=flags[n-7].Split(':')[0];e.Setting(k,!o.Is(k));}
    else if(c=="A")e.Setting("autoConnect",!o.Is("autoConnect"));else if(c=="K")e.Setting("rotateKey",true);else if(c=="L")e.Setting("lan",!o.Is("lan"));else if(c=="R")e.Setting("reconnect",true);
    else if(c=="W"){string x=Ask("[1] Daily   [2] Every connection   [3] Leave it to Obscura");if(x=="1" || x=="2" || x=="3")e.User.Set("KeyChange","\""+(x=="1"?"daily":x=="2"?"connect":"")+"\"");}
   }catch(Exception x){Print(x.Message,"warn");}
  }
 }
}
}
