using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;

namespace Hopscura {
// hopscura-live [part ...]      tests the installed Hopscura with your real VPN, then puts your setup back
// hopscura-live --restore       only puts it back, after a run that was cut off
// It asks the helper for everything in the way the app does. Close Hopscura and Stream Deck first. It prints no addresses, account data or DNS IDs.
// HOPSCURA_ADMIN=<folder>: a program with administrator rights watches it for <step>.go and answers in <step>.done (stop-obscura, custom-dns).
static class Live {
 static int passed,failed;static long asked;static string home="",kept=Path.Combine(Places.Data,"live-test");static string[] only;
 static readonly Platform P=Platform.Here;static readonly Values Machine=new Values(Places.Machine),User=new Values(Places.Settings),Profiles=new Values(Places.Profiles);
 static readonly string Admin=Environment.GetEnvironmentVariable("HOPSCURA_ADMIN")??"",Tool=Os.Win?Places.Installed:"/usr/lib/hopscura/app/hopscura-engine";
 static long Now {get{return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();}}
 static string In(string name){return Path.Combine(Places.Data,name);}
 static JsonObject Read(string name){return Js.Object(Files.TryRead(In(name)));}
 static void Note(string text){Console.WriteLine(DateTime.Now.ToString("HH:mm:ss ")+text);}
 static bool Check(string name,bool ok,string detail=""){if(ok)passed++;else failed++;Note((ok?"PASS ":"FAIL ")+name+(detail==""?"":"  ["+Regex.Replace(detail,@"\s+"," ").Trim()+"]"));return ok;}
 static void Part(string name,Action body){
  if(only.Length>0 && !only.Contains(name,StringComparer.OrdinalIgnoreCase))return;
  Console.WriteLine("\n"+name);try{body();}catch(Exception e){Check(name+" did not finish",false,e.Message+" "+e.StackTrace.Split('\n').FirstOrDefault(l=>l.Contains("Live."))?.Trim().Split('(')[0]);}
 }

 // ---- The helper, as the app uses it
 static string Run(string file,params string[] a){int code;return Run(out code,file,a);}
 static string Run(out int code,string file,params string[] a){
  var how=new ProcessStartInfo(file){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true};foreach(var x in a)how.ArgumentList.Add(x);
  using(var p=Process.Start(how)){p.StandardInput.Close();var err=p.StandardError.ReadToEndAsync();string s=p.StandardOutput.ReadToEnd();p.WaitForExit();code=p.ExitCode;return s+err.Result;}
 }
 static void Begin(bool monitor){
  if(Os.Win){Run(Path.Combine(Environment.SystemDirectory,"schtasks.exe"),"/Run","/TN",monitor?Places.MonitorTask:Places.Task);return;}
  var how=new ProcessStartInfo("/bin/sh"){UseShellExecute=false};foreach(var a in new[]{"-c","exec setsid -f \"$@\" </dev/null >/dev/null 2>&1","sh",Tool,monitor?"--monitor":"--job"})how.ArgumentList.Add(a);using(var p=Process.Start(how))p.WaitForExit();
 }
 static void Beat(){try{File.WriteAllText(In("heartbeat"),Now.ToString());}catch(IOException){}}
 static JsonObject Ask(string action,params (string,object)[] more){
  var o=Js.Make(("action",action),("origin","desktop"));foreach(var x in more)o[x.Item1]=Js.Of(x.Item2);return o;
 }
 static void Start(JsonObject request){
  for(int i=0;i<240;i++){var run=Read("run.json");if(run==null || run.L("done")>0 || Now-run.L("time")>1200000)break;Thread.Sleep(500);}
  Thread.Sleep(300);asked=Now;Files.WriteWhole(In("request.json"),Js.Text(request));Begin(false);
 }
 static readonly string[] Ends={"connected","disconnected","cancelled","error","leak","firewall","dns","killswitch","speed","obscura"};
 static JsonObject Wait(int seconds=200,Action during=null){
  while(Now-asked<seconds*1000){
   Beat();if(during!=null)during();Thread.Sleep(200);var run=Read("run.json");var s=Read("status.json");
   if(run==null || run.L("time")<asked || run.L("done")==0 || s==null || s.L("time")<asked || !Ends.Contains(s.S("stage")))continue;
   s["took"]=Math.Round((run.L("done")-asked)/1000.0,1);return s;
  }
  return Js.Make(("stage","timeout"),("text","nothing after "+seconds+" s"));
 }
 static JsonObject Send(JsonObject request){Start(request);return Wait();}
 static JsonObject Send(string action,params (string,object)[] more){return Send(Ask(action,more));}
 static JsonObject Go(params (string,object)[] more){var o=Ask("connect",("where","International"),("privacyMode",true));foreach(var x in more)o[x.Item1]=Js.Of(x.Item2);return Send(o);}
 static string Say(JsonNode s){return s.S("stage")+" "+s.S("server")+" "+s.S("text")+" "+s.S("took")+" s";}
 static bool Ok(JsonNode s,string stage="connected"){return s.S("stage")==stage;}
 // What the monitor reports, once it is newer than this call.
 static JsonObject State(string want="connected",Func<JsonObject,bool> until=null,int seconds=30){
  long from=Now;JsonObject s;
  do{Beat();Thread.Sleep(400);s=Read("state.json")??new JsonObject();if(Now-from>4000 && Now-s.L("time")>8000){Begin(true);Thread.Sleep(1000);}}
  while(Now-from<seconds*1000 && !(s.L("time")>from && s.S("state")==want && (until==null || until(s))));
  return s;
 }
 static Rules Policy(){return Rules.Of(Machine.Object("RelayPolicy"));}
 static bool Event(string why,long from,int seconds){
  while(Now-from<seconds*1000){Beat();Thread.Sleep(400);if(Files.TryRead(In("events.ndjson")).Split('\n').Reverse().Take(6).Select(Js.Object).Any(e=>e.L("t")>from && e.S("why")==why))return true;}
  return false;
 }

 // ---- What the world sees
 [DllImport("libc",SetLastError=true)] static extern int setsockopt(int socket,int level,int name,byte[] value,int size);
 // The country a site sees, over a new connection. card: bound to the network card, so past the tunnel if that is possible.
 static string Country(bool card=false){
  try{
   using(var c=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)){
    if(card){if(Os.Win)c.Bind(new IPEndPoint(IPAddress.Parse(Card.Ip),0));else{var n=Encoding.ASCII.GetBytes(Card.Name+"\0");if(setsockopt((int)c.Handle,1,25,n,n.Length)!=0)throw new Exception("Not bound to the card");}}
    if(!c.ConnectAsync(IPAddress.Parse("1.1.1.1"),443).Wait(4000))return "none";
    c.ReceiveTimeout=c.SendTimeout=4000;
    using(var s=new SslStream(new NetworkStream(c))){
     s.AuthenticateAsClient("one.one.one.one");s.Write(Encoding.ASCII.GetBytes("GET /cdn-cgi/trace HTTP/1.0\r\nHost: one.one.one.one\r\n\r\n"));
     var m=Regex.Match(new StreamReader(s).ReadToEnd(),@"^loc=(\w+)",RegexOptions.Multiline);return m.Success?m.Groups[1].Value:"none";
    }
   }
  }catch(Exception e) when(!(e.Message.StartsWith("Not bound"))){return "none";}
 }
 static Adapter Card;
 static bool Inside(string seen){return seen!="none" && seen!=home;}
 // Asks its country ten times a second while something happens, with an ordinary connection and one past the tunnel.
 static string Watch(Action body,out bool leaked){
  var seen=new HashSet<string>();bool stop=false;var all=new List<Thread>();
  var clock=new Thread(()=>{while(!stop){foreach(bool card in new[]{false,true}){var t=new Thread(()=>{string x=(card?"past it ":"")+Country(card);lock(seen)seen.Add(x);}){IsBackground=true};lock(all)all.Add(t);t.Start();}Thread.Sleep(120);}});
  clock.Start();try{body();Thread.Sleep(400);}finally{stop=true;clock.Join();}
  foreach(var t in all)t.Join(9000);lock(seen){leaked=seen.Contains(home) || seen.Contains("past it "+home);return "seen from "+string.Join(", ",seen.OrderBy(x=>x));}
 }
 static int Names(){
  int n=0;foreach(var d in new[]{"example.com","wikipedia.org","github.com"}){
   if(Os.Win){WinDns.Clear();if(new WinDns().Resolve(d)==true)n++;}else{int code;Run(out code,"timeout","8","resolvectl","query","--cache=no","--legend=no","-4",d);if(code==0)n++;}
  }
  return n;
 }
 static string Step(string name,int seconds=120){
  string go=Path.Combine(Admin,name+".go"),done=Path.Combine(Admin,name+".done");File.Delete(done);File.WriteAllText(go,"");long from=Now;
  while(Now-from<seconds*1000){if(File.Exists(done)){Thread.Sleep(100);return File.ReadAllText(done);}Beat();Thread.Sleep(250);}
  return "no answer from the program with administrator rights";
 }

 // ---- Your setup
 static string Text(Rules r){return Js.Text(r.Json());}
 static void Copy(string from,string to){Directory.CreateDirectory(to);foreach(var f in Directory.GetFiles(from))File.Copy(f,Path.Combine(to,Path.GetFileName(f)),true);}
 static void Save(){
  if(Directory.Exists(kept))throw new Exception("A run was cut off before it put your setup back. Run hopscura-live --restore first.");
  var s=State(Js.Object(Files.TryRead(In("state.json"))).S("state")=="connected"?"connected":"disconnected");
  if(s.S("state")!="connected" && s.S("state")!="disconnected")throw new Exception("Hopscura does not say whether you are connected: "+s.S("text"));
  if(s.O("dns").S("provider")=="custom" || s.O("dns").S("health")=="paused")throw new Exception("Custom DNS servers and a paused filter cannot be put back by this test. Choose another DNS provider first.");
  string next=kept+".new";if(Directory.Exists(next))Directory.Delete(next,true);
  Copy(Places.Settings,Path.Combine(next,"settings"));Copy(Places.Profiles,Path.Combine(next,"settings","profiles"));
  File.WriteAllText(Path.Combine(next,"setup.json"),Js.Text(Js.Make(("state",s),("rules",Policy().Json()),("kill",Machine.Object("KillSwitch")??new JsonObject()),("spread",User.Text("DnsSpread")))));
  Directory.Move(next,kept);
 }
 static void Restore(){
  Console.WriteLine("\nPutting your setup back");
  var was=Js.Object(File.ReadAllText(Path.Combine(kept,"setup.json")));var first=was.O("state");var rules=Rules.Of(was.O("rules"));
  Func<string,JsonObject,JsonObject> tries=(stage,q)=>{JsonObject r=null;for(int i=0;i<3;i++){r=Send((JsonObject)q.DeepClone());if(Ok(r,stage))break;}return r;};
  if(!Os.Win && P.Service()!="running")Run("sudo","-n","systemctl","start","obscura");
  if(Os.Win)tries("killswitch",Ask("killswitch",("mode","off")));
  tries("firewall",Ask("firewall",("mode","reset")));
  foreach(var folder in new[]{Places.Settings,Places.Profiles}){string from=folder==Places.Settings?Path.Combine(kept,"settings"):Path.Combine(kept,"settings","profiles");foreach(var f in Directory.GetFiles(folder,"*.json"))if(!File.Exists(Path.Combine(from,Path.GetFileName(f))))File.Delete(f);Copy(from,folder);}
  foreach(var name in new[]{"tcp","padding","smallMtu","quantum","autoConnect","lan"})if(first.O("obscura").IsBool(name) && Read("state.json").O("obscura").Is(name)!=first.O("obscura").Is(name))tries("obscura",Ask("obscura",("name",name),("on",first.O("obscura").Is(name))));
  var d=first.O("dns");if(d.S("provider")!="" && State(Read("state.json").S("state")).O("dns").S("provider")!=d.S("provider"))tries("dns",Ask("dns",("mode","set"),("provider",d.S("provider")),("id",d.S("id")),("device",d.S("device"))));
  // Rules are written by connecting with them.
  if(first.S("exit")!="" || rules.Limits || rules.Strict || rules.Split){
   string land=rules.ExitCountry!=""?rules.ExitCountry:first.S("country");var exits=first.S("exit")!=""?new List<string>{first.S("exit")}:new List<string>();
   exits.AddRange(Js.Rows(Js.Object(Files.TryRead(In(Path.Combine("catalog","exits.json"))))?["exits"]).Where(x=>land==""?!x.S("country_code").Equals(home,StringComparison.OrdinalIgnoreCase):x.S("country_code").Equals(land,StringComparison.OrdinalIgnoreCase)).OrderBy(x=>Guid.NewGuid()).Select(x=>x.S("id")).Take(4));
   foreach(var id in exits)if(Ok(Send("connectExit",("exit",id),("relayCountries",rules.Split?rules.BaseOnly:rules.Only),("excludeRelays",rules.Split?rules.BaseExclude:rules.Exclude),("entryServer",rules.Entry),("separateCountries",rules.Split),("strictCountries",rules.Strict))))break;
  }
  if(Os.Win && was.O("kill").Is("on"))tries("killswitch",Ask("killswitch",("mode","on"),("lan",!was.O("kill").IsFalse("lan"))));
  if(first.S("state")=="disconnected")tries("disconnected",Ask("disconnect"));
  foreach(var n in new[]{"ActiveProfile","FirewallReport"}){string f=Path.Combine(kept,"settings",n+".json");if(File.Exists(f))File.Copy(f,Path.Combine(Places.Settings,n+".json"),true);}
  var s=State(first.S("state"));
  // Which country the last exit was in follows from the connection.
  bool same=s.S("state")==first.S("state") && Text(Policy())==Text(rules) && s.O("dns").S("provider")==d.S("provider") && (!Os.Win || (Machine.Object("KillSwitch").Is("on")==was.O("kill").Is("on")));
  if(Check("your setup is back",same,s.S("state")+", DNS "+s.O("dns").S("name")+", kill switch "+s.S("killSwitch")+", rules "+Text(Policy())+(same?"":", they were "+Text(rules))))Directory.Delete(kept,true);
  else Note("What it was is still in "+kept+". Run hopscura-live --restore to try again.");
 }

 static int Main(string[] args){
  try{Console.OutputEncoding=new UTF8Encoding(false);}catch(Exception){}
  only=args.Where(a=>!a.StartsWith("--")).ToArray();Card=P.Physical();if(Card==null){Console.WriteLine("No network.");return 1;}
  if(args.Contains("--restore")){home=Country(true);Restore();return failed>0?1:0;}
  try{Save();}catch(Exception e){Console.WriteLine(e.Message+"\nNothing was changed.");return 1;}
  try{
   if(Os.Win)Send("killswitch",("mode","off"));Send("dns",("mode","set"),("provider","obscura"));Send("firewall",("mode","reset"));Send("disconnect");
   // Rules, schedules and key changes of your own would act during the test.
   User.Delete("AppProfiles","Schedules","Networks","NetworkGuard","RotateHours","KeyChange","ConnectOnStart","SlowSwitch","TrustedOff","TrustedNetworks","NetworkSeen","BlockedExits","VpnPause");
   home=Country();if(home=="none")throw new Exception("The internet does not answer outside the VPN.");Note("Outside the VPN: "+home);Tests();
  }catch(Exception e){Check("The run did not finish",false,e.Message);}
  finally{Restore();}
  Console.WriteLine("\n"+passed+" passed, "+failed+" failed");return failed>0?1:0;
 }
 // A profile for one country.
 static void Away(string name,string land,string more=""){Profiles.Set(name,"{\"where\":\"International\",\"countries\":\""+land+"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false"+more+"}");}
 static bool Has(JsonObject s,string country){return s.S("country")==country;}
 static void Tests(){
  var by=new Dictionary<string,JsonObject>();
  Part("Connect",()=>{
   if(!Os.Win){long from=Now;var x=Send("dns",("mode","set"),("provider","dnssb"));Check("choosing DNS while disconnected",Ok(x,"dns") && Now-from<15000,Say(x));Send("dns",("mode","set"),("provider","obscura"));}
   var r=Go(("countries","NL,DE,SE"));var s=State();string seen=Country();Check("connect",Ok(r) && new[]{"NL","DE","SE"}.Contains(s.S("country")) && Inside(seen),Say(r)+", seen from "+seen);
   s=State("connected",y=>y.L("ms")>0);Check("latency is measured",s.L("ms")>0,s.S("ms")+" ms");
   string was=s.S("server");r=Go(("newExit",true));s=State();Check("new exit",Ok(r) && s.S("server")!=was,was+", then "+Say(r));
   var city=Js.Rows(Js.Object(Files.TryRead(In(Path.Combine("catalog","exits.json"))))["exits"]).Where(x=>"nl de se".Contains(x.S("country_code"))).GroupBy(x=>x.S("country_code")+x.S("city_code")).First(g=>g.Count()>=5).First();
   r=Send("connectExit",("exit",city.S("id")));s=State();Check("one chosen exit",Ok(r) && s.S("exit")==city.S("id"),Say(r));
   var w=s;r=Go(("sameCity",true));s=State();Check("another server in the same city",Ok(r) && s.S("city")==w.S("city") && s.S("server")!=w.S("server"),w.S("server")+", then "+Say(r));
   w=s;r=Send("entry");s=State();Check("new entry server, same exit",Ok(r) && s.S("server")==w.S("server") && s.S("relay")!=w.S("relay"),w.S("server")+" "+w.S("relay")+", then "+s.S("server")+" "+s.S("relay")+" "+Say(r));
   r=Send("connect",("where","International"));s=State();Check("connect by ranking, with pings",Ok(r) && s.S("state")=="connected",Say(r));
   r=Send("obscura",("name","reconnect"));Check("reconnect",Ok(r) && Inside(Country()),Say(r));
   s=State("connected",y=>y.L("port")>0);Check("the port is shown after connecting",new long[]{53,443,50000}.Contains(s.L("port")),"port "+s.S("port")+", "+s.S("transport"));
   was=s.S("server");r=Go(("countries","D1"));Check("a bad country is refused, still connected",Ok(r,"error") && State().S("server")==was,Say(r));
   bool told=false;Start(Ask("connect",("where","International"),("privacyMode",true),("method","compare")));r=Wait(150,()=>{if(!told && Now-asked>4000){File.WriteAllText(In("cancel"),"");told=true;}});
   Check("a cancelled comparison goes back",Ok(r,"cancelled") && State().S("server")==was,Say(r));
  });
  Part("Checks",()=>{
   if(Read("state.json").S("state")!="connected")Go(("countries","NL"));JsonObject r=null;
   // Mullvad's test does not see the DNS servers of every exit.
   foreach(var land in new[]{"","NL","SE","DE"}){if(land!="")Go(("countries",land));r=Send("privacy");if(r.L("checked")>0)break;}
   Check("leak check",Ok(r,"leak") && r.Is("mullvad") && r.Is("dnsOk") && r.S("ipv6")!="leak","Mullvad "+r.S("mullvad")+", DNS "+r.S("dnsOk")+", "+r.S("checked")+" servers, IPv6 "+r.S("ipv6"));
   // Cloudflare refuses the speed test from some exits.
   foreach(var land in new[]{"","SE","DE","IE"}){if(land!="")Go(("countries",land));r=Send("speed");if(Ok(r,"speed"))break;}
   Check("speed test",Ok(r,"speed") && r.N("down")>0,Say(r));
  });
  Part("Kill",()=>{
   bool leaked;string seen;JsonObject r=null,s;if(Read("state.json").S("state")!="connected")Go();
   if(Os.Win){
    string open=Country(true);r=Send("killswitch",("mode","on"),("lan",true));s=State("connected",x=>x.S("killSwitch")=="on");Check("on",Ok(r,"killswitch") && s.S("killSwitch")=="on",Say(r));
    Check("the test itself can see past the tunnel without it",open==home,open);
    using(var p=new System.Net.NetworkInformation.Ping())Check("the router is still reachable",Enumerable.Range(0,3).Any(i=>p.Send(Card.Hop,1000).Status==System.Net.NetworkInformation.IPStatus.Success));
   }
   string inside=Country(),past=Country(true);Check("the tunnel works, past it is blocked",Inside(inside) && past=="none","tunnel "+inside+", past it "+past);
   seen=Watch(()=>r=Go(("newExit",true)),out leaked);Check("nothing leaves from home: new exit",Ok(r) && !leaked,seen+", "+Say(r));
   seen=Watch(()=>r=Send("entry"),out leaked);Check("nothing leaves from home: new entry server",Ok(r) && !leaked,seen+", "+Say(r));
   seen=Watch(()=>r=Send("obscura",("name","reconnect")),out leaked);Check("nothing leaves from home: reconnect",Ok(r) && !leaked,seen+", "+Say(r));
   seen=Watch(()=>r=Go(("countries","SE"),("relayCountries","NL,DE"),("separateCountries",true)),out leaked);Check("nothing leaves from home: new entry server rules",Ok(r) && !leaked,seen+", "+Say(r));
   Send("firewall",("mode","reset"));
   r=Send("disconnect");s=State("disconnected");Check("disconnecting gives the internet back",Country()==home && s.S("killSwitch")==(Os.Win?"ready":s.S("killSwitch")),Say(r)+", "+s.S("killSwitch"));
   r=Go();s=State("connected",x=>x.S("killSwitch")=="on");Check("returns with the next connection",s.S("killSwitch")=="on" && Country(true)=="none",Say(r));
   if(Os.Win){r=Send("killswitch",("mode","off"));s=State("connected",x=>x.S("killSwitch")=="off");Check("off",s.S("killSwitch")=="off" && Country(true)==home,Say(r));}
  });
  Part("Entry",()=>{
   bool on;var r=Go(("countries","SE"),("relayCountries","NL,DE"),("separateCountries",true),("strictCountries",true));var s=State("connected",x=>x.S("route")=="Match");
   Check("entry NL or DE, exit SE, strict",Ok(r) && Has(s,"SE") && new[]{"NL","DE"}.Contains(s.S("relayCountry").ToUpperInvariant()) && s.S("route")=="Match",s.S("relayCountry")+" to "+s.S("country")+", "+s.S("route")+", "+Say(r));
   int n=P.ActiveBlocks(out on).Count;Check("the others are blocked in the firewall",on && n>5,n+" servers");
   r=Send("firewall",("mode","inspect"));Check("inspect",Ok(r,"firewall") && r.Is("enabled"),r.S("count")+" servers, "+Say(r));
   r=Go(("newExit",true));s=State();Check("strict mode keeps the country",Has(s,"SE") || Ok(r,"error"),s.S("country")+", "+Say(r));
   r=Go(("bothHops","Abroad"),("separateCountries",true));s=State();Check("both hops abroad",Ok(r) && s.S("relayCountry").ToUpperInvariant()!=home && !Has(s,home) && s.S("relayCountry").ToUpperInvariant()!=s.S("country"),s.S("relayCountry")+" to "+s.S("country")+", "+Say(r));
   string pin=s.S("relay");Send("firewall",("mode","reset"));r=Go(("entryServer",pin));s=State();Check("only one entry server",Ok(r) && s.S("relay")==pin,Say(r));
   r=Go(("entryServer","A;calc"));Check("a bad entry server is refused",Ok(r,"error"),Say(r));
   r=Send("firewall",("mode","reset"));P.ActiveBlocks(out on);Check("reset removes the rule",Ok(r,"firewall") && !on,Say(r));
  });
  Part("Servers",()=>{
   foreach(var m in Js.Object(Files.TryRead(In(Path.Combine("catalog","mullvad.json")))).O("wireguard").Rows("relays"))by[m.S("hostname")]=m;
   var r=Go(("ownedOnly",true));var s=State();Check("only servers Mullvad owns",Ok(r) && by[s.S("server")].Is("owned"),Say(r));
   r=Go(("countries","DE,NL,SE"),("excludeHosts","DataPacket"));s=State();Check("avoids a hosting company",Ok(r) && by[s.S("server")].S("provider")!="DataPacket",by[s.S("server")].S("provider")+", "+Say(r));
   r=Go(("countries","NL,DE"),("method","compare"));Check("comparing routes",Ok(r) && new[]{"NL","DE"}.Contains(State().S("country")),Say(r));
   Profiles.Set("live-test","{\"where\":\"International\",\"countries\":\"SE\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false,\"dns\":{\"provider\":\"dnssb\"}}");
   r=Send("connect",("where","International"),("profile","live-test"));s=State("connected",x=>x.O("dns").S("provider")=="dnssb");Check("a profile, with its DNS",Ok(r) && Has(s,"SE") && s.O("dns").S("provider")=="dnssb",s.O("dns").S("provider")+", "+Say(r));
   Profiles.Delete("live-test");Send("dns",("mode","set"),("provider","obscura"));
  });
  Part("Dns",()=>{
   // Some exits are refused by some providers.
   var r=Go(("countries","NL,DE,SE"));JsonObject s;int n;
   foreach(var spec in new[]{Ask("dns",("mode","set"),("provider","quad9")),Ask("dns",("mode","set"),("provider","spread"),("providers","dnssb,cloudflare,controld-p0,nextdns-free,adguard-unfiltered")),Ask("dns",("mode","set"),("provider","oblivious"))}){
    string id=spec.S("provider");Func<JsonObject,bool> good=x=>x.O("dns").S("provider")==id && x.O("dns").S("health")=="ok";
    r=Send(spec);s=State("connected",good);n=Names();var d=s.O("dns");Check(id,Ok(r,"dns") && r.Is("ok") && n==3 && good(s) && d.Is("encrypted"),n+" of 3 found, "+d.S("health")+", encrypted "+d.S("encrypted")+" "+d.S("via")+", "+Say(r));
    r=Send("privacy");Check(id+": leak check",r.Is("mullvad") && r.Is("dnsOk"),r.S("checked")+" servers seen");
    r=Send("obscura",("name","reconnect"));s=State("connected",good);n=Names();Check(id+": back after a reconnect",Ok(r) && good(s) && n==3,s.O("dns").S("health")+", "+n+" of 3 found");
   }
   if(Os.Win){Send("killswitch",("mode","on"),("lan",true));n=Names();Check("with the kill switch",n==3,n+" of 3 found");Send("killswitch",("mode","off"));}
   Send("dns",("mode","pause"),("minutes",5));s=State("connected",x=>x.O("dns").S("health")=="paused");n=Names();Check("pause",s.O("dns").S("health")=="paused" && n==3,n+" of 3 found");
   Send("dns",("mode","resume"));s=State("connected",x=>x.O("dns").S("health")=="ok");n=Names();Check("resume",s.O("dns").S("health")=="ok" && n==3,n+" of 3 found");
   r=Send("dns",("mode","set"),("provider","nobody"));Check("an unknown provider is refused",Ok(r,"error"),Say(r));
   r=Send("dns",("mode","speed"));Check("speed test",Ok(r,"dns"),Say(r));
   if(Os.Linux || Admin!=""){
    string said=Os.Linux?Say(Send("dns",("mode","custom"),("servers",new[]{"9.9.9.9","149.112.112.112"}),("template","dns.quad9.net"))):Step("custom-dns-new");
    s=State("connected",x=>x.O("dns").S("provider")=="custom" && x.O("dns").S("health")=="ok");n=Names();Check("custom encrypted servers",s.O("dns").S("provider")=="custom" && s.O("dns").Is("encrypted") && n==3,n+" of 3 found, "+said);
   }
   r=Send("dns",("mode","set"),("provider","obscura"));s=State("connected",x=>x.O("dns").S("provider")=="obscura");n=Names();Check("back to Obscura DNS",s.O("dns").S("provider")=="obscura" && n==3,n+" of 3 found, "+Say(r));
  });
  Part("Settings",()=>{
   if(Read("state.json").S("state")!="connected")Go();var first=State().O("obscura");
   foreach(var name in new[]{"tcp","padding","smallMtu","quantum","autoConnect"}){
    if(!first.IsBool(name)){Note(name+" is not in this version of Obscura");continue;}
    bool was=first.Is(name);string extra="";var r=Send("obscura",("name",name),("on",!was));var a=State("connected",x=>x.O("obscura").Is(name)!=was);
    if(name=="tcp" && !was){Send("obscura",("name","reconnect"));extra=State("connected",x=>x.S("transport").StartsWith("tcp",StringComparison.OrdinalIgnoreCase)).S("transport");}
    Send("obscura",("name",name),("on",was));var b=State("connected",x=>x.O("obscura").Is(name)==was);Check(name+" changes and goes back",a.O("obscura").Is(name)!=was && b.O("obscura").Is(name)==was,r.S("text")+" "+extra);
   }
   Send("obscura",("name","reconnect"));
  });
  Part("Keys",()=>{
   if(Read("state.json").S("state")!="connected")Go();Func<long> at=()=>{long t;long.TryParse(Machine.Text("KeyChanged"),out t);return t;};  // The monitor shows it a little later.
   var r=Send("obscura",("name","rotateKey"));Check("new key",Ok(r,"obscura") && r.Is("ok"),Say(r));
   long k=at();User.Set("KeyChange","\"connect\"");r=Go();Check("new key on connecting",Ok(r) && at()>k,Say(r));
   k=at();User.Set("KeyChange","\"daily\"");r=Go();Check("not twice in a day",Ok(r) && at()==k,Say(r));User.Delete("KeyChange");
  });
  Part("Lan",()=>{
   if(!Os.Win){Note("Obscura does this itself on Linux");return;}
   Func<int> count=()=>Regex.Matches(Run("route.exe","print","-4"),@"(?m)^\s*(10\.0\.0\.0\s+255\.0\.0\.0|172\.16\.0\.0\s+255\.240\.0\.0|192\.168\.0\.0\s+255\.255\.0\.0)\s").Count;
   var r=Send("obscura",("name","lan"),("on",true));int n=count();Check("on adds the routes, the internet stays in the tunnel",n==3 && Inside(Country()),n+" routes, "+Say(r));
   Send("disconnect");int a=count();Go();int b=count();Check("gone after disconnecting, back after connecting",a==0 && b==3,a+", then "+b);
   Send("obscura",("name","lan"),("on",false));n=count();Check("off removes them",n==0,n+" routes");
  });
  Part("Rules",()=>{
   Profiles.Set("live-test","{\"where\":\"International\",\"countries\":\"SE\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false}");
   Go(("countries","NL"));State("connected",x=>Has(x,"NL"));Thread.Sleep(12000);
   string name=Os.Win?"hopscura-sample.exe":"hopscura-sample",copy=Path.Combine(Path.GetTempPath(),name);/* Not the name of this test itself. */File.Copy(Os.Win?Path.Combine(Environment.SystemDirectory,"PING.EXE"):File.ResolveLinkTarget("/bin/bash",true)?.FullName??"/bin/bash",copy,true);
   // A busy connection is not interrupted. Then the rule asks first, and the answer here is yes.
   var b0=P.Counters();Thread.Sleep(6000);var b1=P.Counters();bool auto=b0!=null && b1!=null && (b1[0]+b1[1]-b0[0]-b0[1])*8/6.0<500000;if(!auto)Note("Left out: switching without asking, because this computer is using the connection now");
   User.Set("AppProfiles","[{\"app\":\""+name+"\",\"profile\":\"live-test\",\"auto\":"+(auto?"true":"false")+"}]");
   Func<string,long,int,bool> comes=(why,since,most)=>{string said="";while(Now-since<most*1000){if(Event(why,since,(int)((Now-since)/1000)+2))return true;string id=Read("state.json").O("offer").S("id");if(!auto && id!="" && id!=said){said=id;User.Set("AppAnswer","\""+id+" yes\"");}}return false;};Thread.Sleep(6000);long from=Now;
   var how=new ProcessStartInfo(copy){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=Os.Win,RedirectStandardInput=!Os.Win};foreach(var x in Os.Win?new[]{"-t","127.0.0.1"}:new[]{"-c","read x"})how.ArgumentList.Add(x);
   bool ok;using(var p=Process.Start(how)){if(Os.Win){p.OutputDataReceived+=(o,e)=>{};p.BeginOutputReadLine();}try{ok=comes("program",from,150);var s=State("connected",x=>Has(x,"SE"));Check("a program opens: its profile",ok && Has(s,"SE"),s.S("autoNote"));}finally{from=Now;p.Kill();p.WaitForExit();}}
   ok=comes("programend",from,260);Check("and closes",ok,State().S("autoNote"));User.Delete("AppProfiles");File.Delete(copy);
   Thread.Sleep(17000);Go(("countries","NL"));State("connected",x=>Has(x,"NL"));from=Now;
   User.Set("Schedules","[{\"id\":\"livetest\",\"time\":\""+DateTime.Now.AddMinutes(1).ToString("HH:mm")+"\",\"days\":\"1111111\",\"kind\":\"connect\",\"on\":true,\"profile\":\"live-test\"}]");
   ok=Event("schedule",from,110);User.Delete("Schedules");Check("a schedule",ok && Has(State(),"SE"),State().S("autoNote"));
   Send("disconnect");var d=State("disconnected",x=>x.S("network")!="");Thread.Sleep(12000);from=Now;
   User.Set("Networks",Js.Of(new[]{Js.Make(("network",d.S("network")),("profile","live-test"))}));ok=Event("network",from,60);User.Delete("Networks");Check("a network with its own profile connects",ok && Has(State(),"SE"));
   Profiles.Delete("live-test");
  });
  // Needs the helper of this version.
  int helped;bool newer=Run(out helped,Tool,"-Help").Contains("-Resume");if(!newer)Note("Left out, because the installed helper is older: Pause, City, Never, Site, Trusted, Off");
  if(newer)Part("Pause",()=>{
   var r=Go(("countries","NL"));var s=State();string was=s.S("server");long from=Now;
   r=Send("disconnect",("minutes",1));s=State("disconnected",x=>x.L("pausedUntil")>0);Check("pausing disconnects, and says until when",Ok(r,"disconnected") && s.L("pausedUntil")>from && Country()==home,Say(r));
   bool ok=Event("pause",from,150);double took=(Now-from)/1000.0;s=State();Check("it connects again by itself, to the same exit",ok && took>=55 && s.S("server")==was && Inside(Country()),was+", then "+s.S("server")+" after "+Math.Round(took)+" s");
   Send("disconnect",("minutes",1));Send("disconnect");ok=Event("pause",Now,80);Check("a disconnect during a pause stays",!ok && State("disconnected").S("state")=="disconnected" && Country()==home);
   Send("disconnect",("minutes",5));r=Go(("countries","NL"));s=State();Check("connecting ends a pause",Ok(r) && s.L("pausedUntil")==0,Say(r));
   r=Send("disconnect",("minutes",1441));Check("a pause of more than a day is refused, still connected",Ok(r,"error") && State().S("state")=="connected",Say(r));
  });
  if(newer)Part("City",()=>{
   var r=Go(("cities","nl-ams"));var s=State();Check("a city",Ok(r) && s.S("city")=="Amsterdam" && Inside(Country()),Say(r));
   r=Go(("cities","se-sto,de-fra"));s=State();Check("one of two cities",Ok(r) && new[]{"Stockholm","Frankfurt"}.Any(x=>s.S("city").StartsWith(x)),s.S("city")+", "+Say(r));
   string was=s.S("server");r=Go(("cities","xx-zzz"));Check("a city that does not exist is refused, still connected",Ok(r,"error") && State().S("server")==was,Say(r));
  });
  if(newer)Part("Never",()=>{
   var r=Go(("countries","NL"));var s=State();string was=s.S("exit"),name=s.S("server");User.Set("BlockedExits",Js.Of(new[]{Js.Make(("id",was),("server",name))}));
   r=Go(("countries","NL"),("newExit",true));Check("moves to another",Ok(r) && State().S("exit")!=was,Say(r));string now=State().S("exit");
   r=Send("connectExit",("exit",was));Check("choosing it is refused, still connected",Ok(r,"error") && State().S("exit")==now,Say(r));
   r=Send("connectExit",("exit",was),("back",true));s=State();Check("going back to it takes another in the same country",Ok(r) && s.S("exit")!=was && Has(s,"NL"),Say(r));User.Delete("BlockedExits");
  });
  if(newer)Part("Site",()=>{
   var r=Go(("countries","NL"));string was=State().S("server");
   r=Send("site",("host","example.org"));Check("a site that loads: nothing moves",Ok(r) && r.Is("stayed") && State().S("server")==was,Say(r));
   r=Send("site",("host","nothing.example.org"));Check("one that loads nowhere: back where it was",Ok(r,"error") && State().S("server")==was,Say(r));
   r=Send("site",("host","router.local"));Check("a name at home is refused",Ok(r,"error"),Say(r));
  });
  if(newer)Part("Trusted",()=>{
   Go();var s=State("connected",x=>x.S("network")!="");long from=Now;User.Set("TrustedNetworks",Js.Of(new[]{s.S("network")}));User.Set("NetworkSeen","\"Somewhere else\"");User.Set("TrustedOff","1");
   bool ok=Event("trusted",from,60);Check("joining a trusted network disconnects",ok && State("disconnected").S("state")=="disconnected");Thread.Sleep(16000);
   from=Now;var r=Go();ok=Event("trusted",from,30);Check("connecting there by hand stays",Ok(r) && !ok && State().S("state")=="connected");User.Delete("TrustedOff","TrustedNetworks","NetworkSeen");
  });
  if(newer)Part("Off",()=>{
   foreach(var kind in new[]{"disconnect","pause"}){
    Go(("countries","NL"));State();Thread.Sleep(16000);long from=Now;User.Set("Schedules","[{\"id\":\"livetest\",\"time\":\""+DateTime.Now.AddMinutes(1).ToString("HH:mm")+"\",\"days\":\"1111111\",\"kind\":\""+kind+"\",\"minutes\":1,\"on\":true}]");
    bool ok=Event("schedule",from,110);User.Delete("Schedules");var s=State("disconnected");Check("a scheduled "+kind,ok && s.S("state")=="disconnected" && Country()==home);
    if(kind=="pause")Check("and back after it",Event("pause",Now,120) && State().S("state")=="connected" && Inside(Country()));
   }
   var r=Send("disconnect",("minutes",1),("signin",true));long at=Now;Check("a pause to sign in, and back",Ok(r,"disconnected") && Event("pause",at,120) && State().S("state")=="connected",Say(r));
   int code;string said=Run(out code,Tool,"-City","Amsterdam","-RankOnly","-PrivacyMode");Check("-City in the terminal",code==0 && said.Contains("nl-ams-wg-"),"exit code "+code);
  });
  if(newer)Part("Order",()=>{
   // As after the computer slept: two schedules are due, and the list has the later one first.
   Away("live-test","SE");Away("live-test2","NL");Go(("countries","DE"));State();Thread.Sleep(16000);long from=Now;var t=DateTime.Now;string early=t.AddMinutes(-3).ToString("HH:mm"),late=t.AddMinutes(-2).ToString("HH:mm");
   User.Set("Schedules","[{\"id\":\"livelate\",\"time\":\""+late+"\",\"days\":\"1111111\",\"kind\":\"connect\",\"on\":true,\"profile\":\"live-test2\"},{\"id\":\"liveearly\",\"time\":\""+early+"\",\"days\":\"1111111\",\"kind\":\"connect\",\"on\":true,\"profile\":\"live-test\"}]");
   Func<string[]> ran=()=>Files.TryRead(In("events.ndjson")).Split('\n').Select(Js.Object).Where(e=>e.L("t")>from && e.S("why")=="schedule").Select(e=>e.S("about")).ToArray();
   while(Now-from<90000 && ran().Length<2){Beat();Thread.Sleep(400);}User.Delete("Schedules");Profiles.Delete("live-test","live-test2");
   var s=State();Check("two schedules run in the order of the clock",string.Join(" ",ran())==early+" "+late && Has(s,"NL"),string.Join(" ",ran())+", ends in "+s.S("country"));
  });
  // It runs once in half an hour, because the monitor waits that long after moving.
  if(newer)Part("Rotate",()=>{
   Away("live-test","SE");string last=User.Text("LastProfile");User.Set("LastProfile","\"live-test\"");
   var pick=Js.Rows(Js.Object(Files.TryRead(In(Path.Combine("catalog","exits.json"))))["exits"]).Where(x=>x.S("country_code")=="nl").GroupBy(x=>x.S("city_code")).First(g=>g.Count()>=5).First();
   var r=Send("connectExit",("exit",pick.S("id")));var w=State("connected",x=>x.S("exit")==pick.S("id"));Thread.Sleep(3000);long from=Now;
   User.Set("RotateFrom",Js.Of(Js.Make(("exit",w.S("exit")),("time",Now-100*60000))));User.Set("RotateHours","1");
   bool ok=Event("rotate",from,150);User.Delete("RotateHours","RotateFrom");var s=State();if(last=="")User.Delete("LastProfile");else User.Set("LastProfile",last);Profiles.Delete("live-test");
   Check("a regular change keeps the city that was chosen",ok && s.S("city")==w.S("city") && s.S("server")!=w.S("server"),w.S("server")+", then "+s.S("server")+" "+s.S("city"));
  });
  if(newer)Part("Mine",()=>{
   string mine=Profiles.Text(Engine.Mine),last=User.Text("LastProfile");
   try{
    Away(Engine.Mine,"SE");User.Delete("LastProfile");Send("disconnect");State("disconnected",x=>x.S("network")!="");Thread.Sleep(16000);long from=Now;
    User.Set("NetworkGuard","1");bool ok=Event("guard",from,60);var s=State();Check("without a last profile, My settings are used",ok && Has(s,"SE"),s.S("server")+" "+s.S("country"));
   }finally{User.Delete("NetworkGuard");if(mine=="")Profiles.Delete(Engine.Mine);else Profiles.Set(Engine.Mine,mine);if(last!="")User.Set("LastProfile",last);}
  });
  if(newer)Part("OwnDns",()=>{
   Go(("countries","NL"));Send("dns",("mode","set"),("provider","quad9"));var s=State("connected",x=>x.O("dns").S("provider")=="quad9");bool first=s.O("dns").S("provider")=="quad9";
   Away("live-test","SE",",\"dns\":{\"provider\":\"obscura\"}");var r=Send("connect",("where","International"),("profile","live-test"));s=State("connected",x=>x.O("dns").S("provider")=="obscura");int n=Names();Profiles.Delete("live-test");
   Check("a profile with Obscura DNS, after another provider",first && Ok(r) && Has(s,"SE") && s.O("dns").S("provider")=="obscura" && n==3,s.O("dns").S("provider")+", "+n+" of 3 found, "+Say(r));
   Send("dns",("mode","set"),("provider","obscura"));
  });
  Part("Service",()=>{
   if(Os.Win && Admin==""){Note("Left out: this needs administrator rights");return;}
   Go();if(Os.Win)Send("killswitch",("mode","on"),("lan",true));State("connected",x=>x.S("killSwitch")=="on");
   string said=Os.Win?Step("stop-obscura"):Run("sudo","-n","systemctl","stop","obscura");var s=State("unknown",x=>x.S("service")=="stopped",45);Check("says that the service stopped",s.S("service")=="stopped",said+" "+s.S("text"));
   if(Os.Win){
    string seen=Country(),past=Country(true);Check("the kill switch holds without the service",seen=="none" && past=="none",seen+", past the tunnel "+past);
    var r=Send("disconnect");seen=Country();Check("disconnecting gives the internet back",Ok(r,"disconnected") && seen==home,Say(r)+", seen from "+seen);
    r=Go();Check("connecting starts the service",Ok(r) && Inside(Country()),Say(r));Send("killswitch",("mode","off"));
   }else{
    var r=Go();Check("connecting says how to start it",Ok(r,"error") && r.S("text").Contains("systemctl start"),Say(r));Run("sudo","-n","systemctl","start","obscura");Thread.Sleep(3000);r=Go();Check("connects again",Ok(r) && Inside(Country()),Say(r));
   }
  });
  Part("Terminal",()=>{
   if(Read("state.json").S("state")!="connected")Go();int code;
   string s=Run(out code,Tool,"-Where","International","-RankOnly","-PrivacyMode","-Top","3");Check("ranks exits",code==0 && Regex.Matches(s,@"\b[a-z]{2}-[a-z]{3}-wg-").Count>=3,"exit code "+code);
   s=Run(out code,Tool,"-LeakCheck");Check("leak check",code==0,s.Trim().Split('\n').Last());
   if(!Os.Win){s=Run(out code,Tool,"-Status");Check("status",code==0 && s.Contains("onnected"));s=Run(out code,Tool,"-Where","International","-Action","1","-PrivacyMode");Check("connects",code==0 && Inside(Country()),s.Trim().Split('\n').Last());}
   s=Run(out code,Tool,"-Nonsense");Check("an unknown option is refused",code!=0,s.Trim().Split('\n').Last());
  });
  Part("Disconnect",()=>{var r=Send("disconnect");State("disconnected");int n=Names();Check("disconnect",Ok(r,"disconnected") && Country()==home && n==3,Say(r)+", "+n+" of 3 names found");});
 }
}
}
