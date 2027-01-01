using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {

public sealed class Doh {public string Template="";public bool Auto,Fallback;}
// The few things Windows does for DNS, so that the tests can stand in for it.
public interface IWinDns {
 // The servers in Obscura's own lookup rule. Null while it is not connected.
 string Rule();void Point(string servers);List<string> TunnelServers();List<string> LanServers();void Flush();
 bool CanEncrypt {get;}Doh Known(string ip);void Teach(string ip,Doh how);Dictionary<string,Doh> AllKnown();
 bool ServiceExists();bool ServiceRunning();void StartService();void StopService();void RemoveService();
 // null: no answer. A name that does not exist still proves that the server answered.
 bool? Resolve(string name);
}

// Obscura's service forces every lookup to its DNS with a Windows rule and writes it again on each (re)connect. Another provider
// replaces the rule's servers, and a SYSTEM task puts them back after reconnects. Encrypted DNS goes through dnsproxy, which can use
// QUIC and HTTP/3. Windows' own DNS over HTTPS takes over whenever dnsproxy cannot do its work, with fallback to plain DNS turned off.
public sealed class WindowsDns:DnsBackend {
 readonly Engine e;readonly IWinDns w;Values State {get{return e.Machine;}}
 public WindowsDns(Engine engine,IWinDns windows){e=engine;w=windows;}
 public static string ProxyFile=Path.Combine(Places.Shared,"dnsproxy-0.87.1.exe");
 static readonly string[] Notes={"DnsServers","DnsEdges","DnsHealth","DnsCheckedAt","DnsPausedUntil","DnsError","DnsVia"};
 JsonObject Config(){return State.Object("Dns");}
 public override DnsChoice Current(out bool temp){var c=Config();temp=c.Is("temp");return c==null || temp?null:DnsChoice.From(c);}
 public override List<string> NetworkServers(){return w.LanServers();}
 public override void Allowed(string provider,IEnumerable<string> servers){if((provider=="network" || DnsList.IsLocal(servers.Where(s=>s!=Places.Listener))) && e.KillWanted().On)throw new Exception("The kill switch blocks DNS servers on your own network. Turn it off first, or choose another DNS server.");}

 // The ways dnsproxy can reach a provider, best first. None when only Windows can do it, for example at an unusual port.
 public static List<JsonObject> Ways(DnsChoice c){
  var all=new List<JsonObject>();var m=Regex.Match(c.Template,@"\Ahttps://([A-Za-z0-9.-]+)(/[A-Za-z0-9._~/%-]*)(\{\?dns\})?\z");
  if(c.Relay!="" || !m.Success || DnsList.IsLocal(c.Servers))return all;             // Local: outside the VPN, where dnsproxy may not go
  string host=m.Groups[1].Value,path=m.Groups[2].Value;bool own=c.Provider=="nextdns" || c.Provider=="controld";
  string quic=own?(c.Device==""?c.Tls:""):Regex.IsMatch(c.Provider,@"\A(controld-|adguard|quad9|nextdns-free)")?c.Tls:"";                    // A device name is only sent over HTTPS
  if(quic!="")all.Add(Js.Make(("via","quic"),("name",quic),("host",host),("path",path)));
  all.Add(Js.Make(("via","https"),("name",""),("host",host),("path",path)));
  if(c.Tls!="" && c.Device=="" && c.Provider!="custom")all.Add(Js.Make(("via","tls"),("name",c.Tls),("host",""),("path","")));                // A custom address says nothing about DNS over TLS.
  return all;
 }
 string SpreadKey(){
  // Decides which provider gets which site. Kept, so that a site stays with its provider.
  string key=State.Text("DnsSpreadKey");if(!Regex.IsMatch(key,@"\A[A-Za-z0-9+/]{43}=\z")){key=Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));State.Set("DnsSpreadKey",key);}return key;
 }
 static JsonObject Kept(Doh d){return d==null?null:Js.Make(("template",d.Template),("auto",d.Auto),("fallback",d.Fallback));}
 public override void Set(DnsChoice c,bool wait){
  if(c.Template!="" && !w.CanEncrypt)throw new Exception("Encrypted DNS needs Windows 11 or Windows Server 2022. This version of Windows cannot do DNS over HTTPS.");
  string want=string.Join(";",c.Servers);JsonObject config=null;
  try{
   Remove(true);config=c.Json();config["ways"]=Js.Of(File.Exists(ProxyFile)?Ways(c):new List<JsonObject>());if(c.Relay=="spread")config["key"]=SpreadKey();
   if(c.Template!=""){
    // What has to be undone is written down before anything changes, so removal can always finish.
    config["doh"]=Js.Of(c.Servers.Select(ip=>Js.Make(("ip",ip),("prev",Kept(w.Known(ip))))));State.Set("Dns",config);
    foreach(var ip in c.Servers)w.Teach(ip,new Doh{Template=c.Template,Auto=true});
   }else State.Set("Dns",config);
   // Hopscura's own DNS service takes a moment to start. It switches to itself then. Until that, Mullvad's DNS inside the VPN answers.
   if(w.Rule()!=null)w.Point(c.Relay!=""?Places.Mullvad:want);
   w.Flush();w.StartService();
   if(c.Relay!="" && wait && w.Rule()!=null){
    long from=e.P.Ticks;
    while(w.Rule()!=want){
     string problem=State.Text("DnsError");if(problem!="")throw new Exception("Hopscura's DNS service did not start. "+problem);
     if(e.P.Ticks-from>25000)throw new Exception("Hopscura's DNS service did not start.");e.P.Sleep(300);
    }
    w.Flush();
   }
  }catch(Exception x){
   // Half-applied DNS would leave plain lookups going to an encrypted provider. Put Obscura's own back.
   string problem=Reset();if(problem!="")throw new Exception("Could not change DNS, or put Obscura's own back. Choose Obscura DNS to try again. "+x.Message);
   throw new Exception("Could not change DNS, so Obscura's own is back in use. "+x.Message);
  }
  if(c.Next && wait && w.Rule()!=null){
   e.Say("Finding the nearest NextDNS servers through the VPN...");long from=e.P.Ticks;string picked;
   do{e.P.Sleep(500);picked=State.Text("DnsServers");}while(picked=="" && e.P.Ticks-from<30000);
   if(picked!="")e.Say("Using: "+picked);else e.Warn("Still choosing servers. Check the DNS line in a moment.");
  }
 }
 public override void Remove(){Remove(false);}
 // keepRule: another provider follows. Until then Mullvad's DNS inside the VPN answers.
 void Remove(bool keepRule){
  var config=Config();w.StopService();
  if(config==null && !w.ServiceExists())return;
  // Away from the old servers before their encryption goes. Otherwise Windows would ask them in plain text for a moment.
  if(w.Rule()!=null){var own=keepRule?new List<string>():w.TunnelServers();if(own.Count==0)own=new List<string>{Places.Mullvad};w.Point(string.Join(";",own));w.Flush();}
  foreach(var d in config.Rows("doh")){var prev=d.O("prev");w.Teach(d.S("ip"),prev==null?null:new Doh{Template=prev.S("template"),Auto=prev.Is("auto"),Fallback=prev.Is("fallback")});}
  // NextDNS entries (its usual and nearest servers) all use the profile's address, which Windows never ships.
  if(config.S("provider")=="nextdns")foreach(var d in w.AllKnown().Where(x=>x.Value.Template==config.S("template")))w.Teach(d.Key,null);
  w.RemoveService();State.Delete(Notes);State.Delete("Dns");             // Last: it holds what has to be undone, so after a failure this can run again.
 }
 public override void Pause(int minutes){
  if(w.Rule()==null)throw new Exception("Connect Obscura first.");
  string until=(e.P.Unix+minutes*60000L).ToString();
  if(Config()==null){
   if(!w.Rule().StartsWith("100.64.0."))throw new Exception("There is no DNS filter to pause.");
   State.Set("DnsPausedUntil",until);State.Set("Dns",Js.Make(("temp",true)));w.StartService();
  }
  State.Set("DnsPausedUntil",until);w.Point(Places.Mullvad);w.Flush();e.Say("DNS filter paused for "+minutes+" min. Lookups use Mullvad DNS inside the VPN.","warn");
 }
 public override void Resume(){
  if(Config()==null)return;
  State.Set("DnsPausedUntil","0");long from=e.P.Ticks;while(w.Rule()==Places.Mullvad && e.P.Ticks-from<20000)e.P.Sleep(400);
  if(w.Rule()==Places.Mullvad)throw new Exception("The DNS filter did not come back. Lookups still use Mullvad DNS inside the VPN. Choose your DNS provider again.");
  e.Say("DNS filter is back on.","good");
 }
 // A pause has no choice of its own, but it needs the service too: that ends it. Setting a choice forgets a pause, so that is put back.
 public override void Again(){
  bool temp;var c=Current(out temp);string until=State.Text("DnsPausedUntil");
  if(c==null){if(temp)w.StartService();return;}
  Set(c,false);long at;if(long.TryParse(until,out at) && at>e.P.Unix)State.Set("DnsPausedUntil",until);
 }
 // True when Windows uses DNS over HTTPS for every one of these servers and never falls back to plain DNS.
 bool Encrypted(string servers,string template){return servers!="" && template!="" && servers.Split(';').All(ip=>{var d=w.Known(ip);return d!=null && d.Template==template && d.Auto && !d.Fallback;});}
 long Number(string name){long n;return long.TryParse(State.Text(name),out n)?n:0;}
 // health: ok, checking, failing, paused, applying, stopped, waiting (Obscura is disconnected)
 public override JsonObject Info(){
  var config=Config();string now=w.Rule();long time=e.P.Unix,until=Number("DnsPausedUntil");
  var o=Js.Make(("provider","obscura"),("name","Obscura DNS"),("id",""),("device",""),("encrypted",false),("servers",now??""),("note",""),("pausedUntil",0),("health",now==null?"waiting":"ok"),("relay",""),("over",""),("via",""));
  if(config!=null && !config.Is("temp")){
   var c=DnsChoice.From(config);o["provider"]=c.Provider;o["name"]=c.Name;o["id"]=c.Id;o["device"]=c.Device;o["relay"]=c.Relay;if(c.Next)o["note"]=State.Text("DnsServers");
   o["over"]=string.Join(", ",c.Over.Select(DnsList.Of).Where(p=>p!=null).Select(p=>p.Name.Split(',')[0]).Distinct());
   bool proxy=config.Rows("ways").Count>0,proxied=proxy && now==Places.Listener,ours=proxied || (now!=null && !Regex.IsMatch(now,@"^(10\.64\.0\.1|100\.64\.0\.\d+)$") && (c.Next || now==string.Join(";",c.Servers)));
   string kept=State.Text("DnsHealth"),health=now==null?"waiting":!w.ServiceRunning()?"stopped":!ours?"applying":kept!="" && Math.Abs(time-Number("DnsCheckedAt"))<200000?kept:"checking",via=State.Text("DnsVia");
   o["health"]=health;
   // Windows also answers while dnsproxy starts. It is only named once dnsproxy did not work.
   if(proxy && ours){o["via"]=proxied || via=="windows"?via:"";if(proxied)o["servers"]=string.Join(";",c.Servers);}
   if(ours)o["encrypted"]=c.Relay!="" || proxied?health!="stopped":Encrypted(now,c.Template);
  }
  if(until>time && config!=null){o["pausedUntil"]=until;o["health"]="paused";o["encrypted"]=false;}
  return o;
 }
 public override bool Works(){for(int i=0;i<5;i++){w.Flush();if(w.Resolve("example.com")==true)return true;e.P.Sleep(700);}return false;}
 public override void Lookup(string name){w.Resolve(name);}
 public override List<string> InUse(){
  var all=new List<string>();string now=w.Rule();if(now!=null)all.AddRange(now.Split(';').Where(x=>x!=Places.Listener));
  bool temp;var c=Current(out temp);if(c!=null){all.InsertRange(0,State.Text("DnsEdges").Split(';').Where(x=>x!=""));all.AddRange(c.Servers.Where(x=>x!=Places.Listener));}
  return all.Distinct().ToList();
 }
 public override List<JsonObject> ProviderServers(string token){
  try{
   bool temp;var c=Current(out temp);if(c==null || w.Rule()==Places.Mullvad)return new List<JsonObject>();
   string mine=token.Substring(0,23)+(token[23]=='0'?"1":"0"),name=mine+".dnsleak.am.i.mullvad.net";     // A name of its own, for the same test page
   if(AskEach(e,c,name)){}
   else if(c.Relay!="")e.MeasureDns(Places.Listener,"",name,2,"127.0.0.1");
   else{if(c.Tls=="")return new List<JsonObject>();e.MeasureDns(InUse().First(),c.Next?"dns.nextdns.io":c.Tls,name,2,"");}
   e.P.Sleep(1000);return Js.Rows(e.ReadJson("https://am.i.mullvad.net/dnsleak/"+mine));
  }catch(Exception){return new List<JsonObject>();}
 }
}

public interface IProxy {bool Running {get;}void Start(string[] servers,JsonObject way);void Stop();bool Answers(string name);}
public sealed class RealProxy:IProxy {
 public bool Running {get{return DnsProxy.Running;}}
 public void Start(string[] servers,JsonObject way){DnsProxy.Start(WindowsDns.ProxyFile,Places.Listener,53,servers,way.S("via"),way.S("name"),way.S("host"),way.S("path"));}
 public void Stop(){DnsProxy.Stop();}
 // Slow counts as no answer: then QUIC failed and only its own fallback answered.
 public bool Answers(string name){return DnsProxy.Answers(name,Places.Listener,53,1900);}
}

// The SYSTEM task. It only changes Obscura's own rule, and only while that rule exists (Obscura connected).
// Lookups are checked every minute. A provider that stops answering is reported, never replaced with plain DNS.
// With dnsproxy: each way to reach the provider is tried in turn, best first, and Windows' own DNS over HTTPS is the last one.
// Windows answers while dnsproxy starts and at once when it stops. While Windows answers, dnsproxy gets a new chance every minute.
public sealed class DnsKeeper {
 readonly Engine e;readonly IWinDns w;readonly IProxy proxy;readonly JsonObject config;readonly DnsChoice c;readonly List<JsonObject> ways;
 string current="";string[] ips;int fails,way=-1;DateTime lastCheck,retry=DateTime.MaxValue;
 public Func<string[],List<Edge>> FindEdges;
 public DnsKeeper(Engine engine,IWinDns windows,IProxy proxy){
  e=engine;w=windows;this.proxy=proxy;config=e.Machine.Object("Dns");if(config==null)throw new Exception("There is no DNS choice.");
  c=DnsChoice.From(config);ways=config.Rows("ways");ips=c.Servers;lastCheck=e.P.Now;FindEdges=x=>Edge.Nearest(e.P);
 }
 void Save(string name,string value){e.Machine.Set(name,value);}
 void Point(string servers){w.Point(servers);w.Flush();}
 string Probe {get{return Guid.NewGuid().ToString("N")+"."+(c.Next?"test.nextdns.io":"example.com");}}
 // Starts at this way and returns the first that works. -1: none, so Windows keeps answering.
 int Use(int from){
  for(int i=from;i<ways.Count;i++)try{proxy.Start(ips,ways[i]);for(int n=0;n<2;n++)if(proxy.Answers(Probe)){Save("DnsVia",ways[i].S("via"));return i;}}catch(Exception){}
  try{proxy.Stop();}catch(Exception){}
  Save("DnsVia","windows");return -1;
 }
 void Proxied(int from){way=Use(from);if(way>=0){current=Places.Listener;Point(current);}}
 void Direct(){way=-1;retry=e.P.Now.AddSeconds(60);current=string.Join(";",ips);Point(current);}
 // One look. False: it is done.
 public bool Pass(){
  long until;long.TryParse(e.Machine.Text("DnsPausedUntil"),out until);long left=until-e.P.Unix;bool paused=left>0 && left<=3660000;
  if(config.Is("temp") && !paused){
   if(w.Rule()!=null){var own=w.TunnelServers();if(own.Count>0)Point(string.Join(";",own));}
   e.Machine.Delete("Dns","DnsPausedUntil");w.RemoveService();return false;
  }
  string v=w.Rule();if(v==null)return true;
  var now=e.P.Now;
  if(paused){if(v!=Places.Mullvad)Point(Places.Mullvad);current="";}
  else if(v!=current){
   ips=c.Servers;string note="";
   if(c.Next){
    e.P.Sleep(1000);var near=FindEdges(ips);
    if(near.Count>0){ips=near.Select(x=>x.Ip).ToArray();note=string.Join(", ",near.Select(x=>x.Name+" "+x.Ms+" ms"));}else note="anycast fallback";
    foreach(var ip in ips)w.Teach(ip,new Doh{Template=c.Template,Auto=true});
    foreach(var d in w.AllKnown().Where(x=>x.Value.Template==c.Template && !ips.Contains(x.Key) && !c.Servers.Contains(x.Key)))w.Teach(d.Key,null);
    Save("DnsEdges",near.Count>0?string.Join(";",ips):"");
   }
   current=string.Join(";",ips);if(v!=current)Point(current);
   Save("DnsServers",note);if(ways.Count>0){retry=e.P.Now.AddSeconds(60);Proxied(0);}
   fails=0;lastCheck=e.P.Now.AddSeconds(-57);
  }else if(way>=0 && !proxy.Running){
   // Started again right away, unless it only just started.
   bool again=now>=retry;Direct();if(again)Proxied(0);else Save("DnsVia","windows");
  }else if(ways.Count>0 && way<0 && now>=retry){
   retry=now.AddSeconds(60);Proxied(0);if(way>=0){fails=0;lastCheck=e.P.Now.AddSeconds(-57);}
  }else if((now-lastCheck).TotalSeconds>=60){
   lastCheck=now;
   if(way>=0?proxy.Answers(Probe):w.Resolve(Probe)!=null){fails=0;Save("DnsHealth","ok");Save("DnsCheckedAt",e.P.Unix.ToString());}
   else{
    fails++;
    if(fails>=2 && way>=0){int next=way+1;fails=0;Direct();Proxied(next);}                     // Windows answers first, then the next way gets its chance.
    else if(fails>=2 && c.Next && current!=string.Join(";",c.Servers)){ips=c.Servers;current=string.Join(";",ips);fails=0;Point(current);Save("DnsEdges","");Save("DnsServers","anycast fallback (nearest servers stopped answering)");}
    else if(fails>=2){Save("DnsHealth","failing");Save("DnsCheckedAt",e.P.Unix.ToString());}
    if(fails>0)lastCheck=now.AddSeconds(-45);
   }
  }
  return true;
 }
 public void Run(){
  if(c.Relay!="")try{DnsRelay.Start(Places.Listener,53,c.Upstreams(),DnsList.Relays,c.Relay=="spread",config.S("key")==""?new byte[0]:Convert.FromBase64String(config.S("key")));}catch(Exception x){Save("DnsError",x.Message);throw;}
  while(true){try{if(!Pass())return;}catch(Exception){}e.P.Sleep(2000);}
 }
}
// NextDNS's usual addresses can lead far away. So after every (re)connect this does what ping.nextdns.io does: it gets the servers
// near the exit, times a connection to each and uses the two fastest, from two hosting companies if possible.
public sealed class Edge {
 public string Ip,Name;public double Ms;public string Company {get{return Name.Split('-')[0];}}
 public static List<Edge> Pick(IEnumerable<Edge> all){
  var s=all.OrderBy(x=>x.Ms).ToList();if(s.Count==0)return s;var other=s.FirstOrDefault(x=>x.Company!=s[0].Company)??s.Skip(1).FirstOrDefault();return other==null?s.Take(1).ToList():new List<Edge>{s[0],other};
 }
 public static List<Edge> Nearest(Platform p){
  var found=new List<Edge>();
  foreach(var s in Js.Rows(Js.Parse(p.Try("https://dns.nextdns.io/servers",null,System.Net.Sockets.AddressFamily.InterNetwork,4000,8000))).Take(10)){
   string ip=s.Arr("ips")==null?null:s.Arr("ips").Select(Js.Plain).FirstOrDefault(x=>Net.Public(x));if(ip==null)continue;
   var times=new List<double>();for(int i=0;i<3;i++)try{using(var t=new System.Net.Sockets.TcpClient()){var clock=System.Diagnostics.Stopwatch.StartNew();if(t.ConnectAsync(ip,443).Wait(4000))times.Add(clock.Elapsed.TotalMilliseconds);}}catch(Exception){}
   if(times.Count>=2)found.Add(new Edge{Ip=ip,Ms=Math.Round(times.OrderBy(x=>x).ElementAt(1)),Name=Regex.Replace(s.S("hostname"),@"-\d+\.edge\.nextdns\.io$","")});
  }
  return Pick(found);
 }
}
}
