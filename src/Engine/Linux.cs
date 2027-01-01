using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hopscura {

public sealed class LinuxPlatform:Platform {
 const string SavedRules="/etc/hopscura/entry-servers.txt";
 static string Root(string tool){return Path.Combine(Places.Shared,tool);}
 // The answer of a small program, and how it ended.
 public static string Run(out int code,string input,string exe,params string[] arguments){
  var how=new ProcessStartInfo(exe){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=input!=null};foreach(var a in arguments)how.ArgumentList.Add(a);
  try{
   using(var p=Process.Start(how)){
    p.ErrorDataReceived+=(o,e)=>{};p.BeginErrorReadLine();
    if(input!=null){p.StandardInput.Write(input);p.StandardInput.Close();}
    string text=p.StandardOutput.ReadToEnd();p.WaitForExit();code=p.ExitCode;return text;
   }
  }catch(System.ComponentModel.Win32Exception){code=127;return "";}
 }
 static string Run(string exe,params string[] arguments){int code;return Run(out code,null,exe,arguments);}
 // In a terminal sudo asks for the password. The app has no terminal, so there the desktop asks, unless sudo needs none.
 public static bool AsRoot(string tool,string[] arguments,string input){
  string file=Root(tool);if(!File.Exists(file))throw new Exception("This needs the installed version. Run sudo ./install.sh in Hopscura's folder first.");
  int code;Run(out code,null,"sudo","-n","true");string how="sudo";
  if(code!=0 && Console.IsInputRedirected)how="pkexec";
  if(code!=0 && how=="sudo"){
   // The password goes straight to sudo.
   var p=new ProcessStartInfo("sudo"){UseShellExecute=false};foreach(var a in new[]{"-v"})p.ArgumentList.Add(a);using(var x=Process.Start(p)){x.WaitForExit();if(x.ExitCode!=0)return false;}
  }
  Run(out code,input??"",how,new[]{file}.Concat(arguments).ToArray());return code==0;
 }

 // ---- Obscura's service: a socket. It says hello first, then takes one command and closes after its reply.
 public override bool ObscuraInstalled(){return File.Exists("/usr/bin/obscura");}
 public override string Service(){if(!ObscuraInstalled())return "missing";string s=Run("systemctl","is-active","obscura.service").Trim();return s=="active"?"running":s=="activating"?"starting":"stopped";}
 public override void StartService(){throw new Exception("Start it with: sudo systemctl start obscura");}
 public override string LogFile {get{return "/var/log/obscura/rust-log.ndjson";}}
 public override bool MayControl(){try{Ask(Js.Make(("getStatus",Js.Make(("knownVersion",null)))));return true;}catch(Exception){return false;}}
 static byte[] Read(Stream s,int n){var b=new byte[n];try{s.ReadExactly(b);}catch(EndOfStreamException){throw new Exception("Obscura's service closed the connection.");}return b;}
 static int Size(Stream s,int most){var h=Read(s,4);Array.Reverse(h);uint n=BitConverter.ToUInt32(h,0);if(n>most)throw new Exception("The reply of Obscura's service was too large.");return (int)n;}
 public static string[] Sockets={"/run/obscura.sock","/run/obscura-live-groups.sock"};
 NetworkStream Open(int ms){
  bool refused=false;
  // The second socket is for a user who was added to the group since signing in.
  foreach(var path in Sockets){
   var socket=new Socket(AddressFamily.Unix,SocketType.Stream,ProtocolType.Unspecified);bool kept=false;
   try{
    if(ms>0)socket.ReceiveTimeout=socket.SendTimeout=ms;
    try{socket.Connect(new UnixDomainSocketEndPoint(path));}
    catch(SocketException e){
     if(e.SocketErrorCode==SocketError.AccessDenied){refused=true;continue;}
     if(!ObscuraInstalled())throw new Exception("Obscura is not installed. Get it from obscura.net.");
     throw new Exception("Obscura's service is not running. Start it with: sudo systemctl start obscura");
    }
    var s=new NetworkStream(socket,true);var hello=Js.Parse(Encoding.UTF8.GetString(Read(s,Size(s,4096))));
    if(hello.Has("denied") && !hello.IsFalse("denied")){refused=true;continue;}
    kept=true;return s;
   }finally{if(!kept)socket.Dispose();}
  }
  throw new Exception(refused?"Your user may not control Obscura yet. Run this once: sudo obscura add-operator $USER":"Obscura's service did not answer.");
 }
 static void Send(Stream s,JsonObject command){var body=Encoding.UTF8.GetBytes(Js.Text(command));var head=BitConverter.GetBytes((uint)body.Length);Array.Reverse(head);s.Write(head,0,4);s.Write(body,0,body.Length);s.Flush();}
 public override JsonNode Ask(JsonObject command,int timeoutMs=0){
  using(var s=Open(timeoutMs)){
   Send(s,command);var all=new MemoryStream();var part=new byte[65536];int n;
   while((n=s.Read(part,0,part.Length))>0){all.Write(part,0,n);if(all.Length>10000000)throw new Exception("The reply of Obscura's service was too large.");}
   if(all.Length==0)throw new Exception("Obscura's service closed the connection.");
   return WindowsPlatform.Reply(Encoding.UTF8.GetString(all.ToArray()));
  }
 }
 sealed class SocketWatch:IWatch {
  readonly Stream s;readonly Task read;readonly Stopwatch clock=Stopwatch.StartNew();
  public SocketWatch(Stream s,string version){this.s=s;Version=version;read=s.ReadAsync(new byte[4],0,4);}
  public string Version {get;private set;}public long Age {get{return clock.ElapsedMilliseconds;}}
  public bool Wait(int ms){try{return read.Wait(ms);}catch(AggregateException){return true;}}
  public void Dispose(){s.Dispose();}
 }
 public override IWatch Watch(string version){var s=Open(1000);try{Send(s,Js.Make(("getStatus",Js.Make(("knownVersion",version)))));return new SocketWatch(s,version);}catch{s.Dispose();throw;}}

 // ---- The network
 static string AddressOf(string name){return Js.Rows(Js.Parse(Run("ip","-j","-4","addr","show","dev",name))).SelectMany(x=>x.Rows("addr_info")).Where(x=>x.S("family")=="inet").Select(x=>x.S("local")).FirstOrDefault(x=>x!="")??"";}
 public override Adapter Physical(){
  var r=Js.Rows(Js.Parse(Run("ip","-j","-4","route","show","default"))).Where(x=>x.S("dev")!="" && !Regex.IsMatch(x.S("dev"),"obscura|^wg|^tun|tailscale")).OrderBy(x=>x.L("metric")).FirstOrDefault();
  if(r==null)return null;string ip=AddressOf(r.S("dev"));return ip==""?null:new Adapter{Ip=ip,Name=r.S("dev"),Hop=r.S("gateway")};
 }
 public override string TunnelSource(){string ip=AddressOf("obscuravpn");if(ip=="")throw new Exception("Obscura's tunnel is not up.");return ip;}
 public override string NetworkName(){var a=Physical();return a==null?"":Run("nmcli","-e","no","-g","GENERAL.CONNECTION","device","show",a.Name).Split('\n')[0].Trim();}
 // NetworkManager's own last check. Without NetworkManager, or with its check turned off, nobody knows.
 public override string Online(){string s=Run("nmcli","networking","connectivity").Trim();return new[]{"full","portal","limited","none"}.Contains(s)?s:"";}
 public override int[] Ping(string source,string[] targets,int timeoutMs,int parallel){return Pings.Run(targets,timeoutMs,parallel);}
 // On Linux only the short names are there, cut at 15 characters. The file behind the process has the whole one.
 public override List<string> Programs(){
  var all=new List<string>();
  foreach(var p in Process.GetProcesses())using(p){try{all.Add(p.ProcessName);}catch(Exception){}try{string f=File.ResolveLinkTarget("/proc/"+p.Id+"/exe",false)?.Name;if(f!=null)all.Add(f);}catch(Exception){}}
  return all;
 }
 public override bool LanAccess(Values machine){try{return Ask(Js.Make(("getStatus",Js.Make(("knownVersion",null)))),5000).Is("localNetworkAccess");}catch(Exception){return true;}}
 public override void SetLanAccess(Values machine,bool on){Ask(Js.Make(("setLocalNetworkAccess",Js.Make(("enable",on)))));}

 // ---- Entry server rules: a firewall table of our own, next to Obscura's. entry-rules and dns-rules are the only tools that run as root.
 public override List<string> SavedBlocks(){return File.Exists(SavedRules)?File.ReadAllLines(SavedRules).Where(Net.Public).ToList():null;}
 public override void SetBlocks(List<string> addresses){
  var saved=SavedBlocks();if(addresses.Count==0 && (saved==null || saved.Count==0))return;            // Nothing to change, so no password.
  if(!AsRoot("entry-rules",new[]{addresses.Count>0?"set":"clear"},addresses.Count>0?string.Join("\n",addresses)+"\n":null))throw new Exception("The entry server rules were not changed. They need your password, and nftables.");
 }
 public override List<string> ActiveBlocks(out bool enabled){var s=SavedBlocks();enabled=s!=null && s.Count>0 && AsRoot("entry-rules",new[]{"check"},null);return enabled?s:new List<string>();}

 public override DnsBackend Dns(Engine engine){return new LinuxDns(engine);}
 public override bool JobBusy(){return false;}             // Engine.JobRunning says it.
 public override void StartJob(){
  var how=new ProcessStartInfo("/bin/sh"){UseShellExecute=false};foreach(var a in new[]{"-c","exec setsid -f \"$@\" </dev/null >/dev/null 2>&1","sh",Environment.ProcessPath,"--job"})how.ArgumentList.Add(a);using(var p=Process.Start(how))p.WaitForExit();
 }
 public override bool Alive(int pid){try{return File.ReadAllText("/proc/"+pid+"/comm").StartsWith("hopscura-engin");}catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}}
}

// dns-rules points Obscura's connection at the chosen provider, and its service keeps it that way. Encrypted ones are reached through
// --dns-service, because systemd-resolved does not check who answers.
public sealed class LinuxDns:DnsBackend {
 public static string Choice="/etc/hopscura/dns.conf",Run="/run/hopscura",Link="/sys/class/net/obscuravpn";
 readonly Engine e;public LinuxDns(Engine engine){e=engine;}
 static Dictionary<string,string> Lines(string path){
  var all=new Dictionary<string,string>();foreach(var l in File.ReadAllLines(path)){var p=l.Split('=',2);all[p[0]]=p.Length>1?p[1]:"";}return all;
 }
 // Obscura leaves its adapter in place after disconnecting, but without DNS servers.
 static bool Connected {get{return Directory.Exists(Link) && Now()!="";}}
 static long Paused(){long until;return long.TryParse(Files.TryRead(Path.Combine(Run,"dns.pause")).Trim(),out until) && until*1000>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()?until*1000:0;}
 static string At(IDictionary<string,string> d,string k){string v;return d.TryGetValue(k,out v)?v:"";}
 public override DnsChoice Current(out bool temp){
  temp=false;Dictionary<string,string> c;
  try{c=Lines(Choice);}catch(UnauthorizedAccessException){throw new Exception("Sign out and in again, so that Hopscura can read its DNS settings.");}catch(IOException){temp=Paused()>0;return null;}
  return new DnsChoice{Provider=At(c,"provider"),Name=At(c,"name"),Id=At(c,"id"),Device=At(c,"device"),Servers=At(c,"servers").Split(' '),Template=At(c,"template"),Relay=At(c,"relay"),Over=At(c,"over").Split(',').Where(x=>x!="").ToArray()};
 }
 static string Now(){int code;string s=LinuxPlatform.Run(out code,null,"resolvectl","dns","obscuravpn");return code!=0?"":Regex.Replace(Regex.Replace(s.Trim(),@"^[^:]*:\s*",""),@"\s+",";");}
 // The servers in use, or null while Obscura is not connected. Behind the relay: the ones it asks.
 string InRule(){if(!Connected)return null;string now=Now();if(now==Places.Listener){bool t;var c=Current(out t);if(c!=null)return string.Join(";",c.Servers);}return now;}
 public override List<string> InUse(){return (InRule()??"").Split(';').Where(x=>x!="").ToList();}
 public override void Allowed(string provider,IEnumerable<string> servers){if(provider=="network")throw new Exception("Obscura for Linux blocks DNS outside the VPN, so your network's own DNS cannot be used.");}
 // What dns-rules saves, one name=value per line.
 public static List<string> LinesOf(DnsChoice c,Func<string> key){
  var l=new List<string>{"provider="+c.Provider,"name="+c.Name,"id="+c.Id,"device="+c.Device,"servers="+string.Join(" ",c.Servers),"template="+c.Template,"relay="+c.Relay,"over="+string.Join(",",c.Over)};
  if(c.Next)l.Add("nextdns=1");
  if(c.Relay!=""){
   l.Add("mode="+c.Relay);if(c.Relay=="spread")l.Add("key="+key());
   foreach(var u in c.Upstreams())l.Add("up="+u.Key+"|"+string.Join(",",u.Addresses)+"|"+u.Tls+"|"+u.Target);
   if(c.Relay=="oblivious")foreach(var r in DnsList.Relays)l.Add("via="+r);
  }else if(c.Tls!=""){l.Add("mode=single");l.Add("up="+c.Provider+"|"+string.Join(",",c.Servers)+"|"+(c.Device==""?"":c.Device+"-")+c.Tls+"|");}        // The device is part of the name.
  return l;
 }
 string SpreadKey(){string k=e.Machine.Text("DnsSpreadKey");if(!Regex.IsMatch(k,@"\A[A-Za-z0-9+/]{43}=\z")){k=Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));e.Machine.Set("DnsSpreadKey",k);}return k;}
 public override void Set(DnsChoice c,bool wait){
  int code;LinuxPlatform.Run(out code,null,"resolvectl","--version");if(code!=0)throw new Exception("Choosing a DNS provider needs systemd-resolved, which this computer does not have.");
  if(!LinuxPlatform.AsRoot("dns-rules",new[]{"set"},string.Join("\n",LinesOf(c,SpreadKey))+"\n"))throw new Exception("DNS was not changed. That needs your password.");
  if(wait && Connected){
   long from=e.P.Ticks;bool encrypted=c.Relay!="" || c.Tls!="";
   while(encrypted && !Now().Contains(Places.Listener)){
    if(e.P.Ticks-from>30000){string problem=Reset();throw new Exception("Hopscura's DNS service did not start"+(problem!=""?". Choose Obscura DNS to go back":", so Obscura's own DNS is back in use")+". To see why: journalctl -u hopscura-dns-relay");}
    e.P.Sleep(300);
   }
  }
 }
 public override void Remove(){bool temp;if(Current(out temp)==null)return;if(!LinuxPlatform.AsRoot("dns-rules",new[]{"clear"},null))throw new Exception("That needs your password.");}      // Nothing to undo, so no password.
 public override void Pause(int minutes){
  if(!Connected)throw new Exception("Connect Obscura first.");bool temp;
  if(Current(out temp)==null && !(InRule()??"").StartsWith("100.64.0."))throw new Exception("There is no DNS filter to pause.");
  if(!LinuxPlatform.AsRoot("dns-rules",new[]{"pause",minutes.ToString()},null))throw new Exception("The DNS filter was not paused.");
  long from=e.P.Ticks;while(Now()!=Places.Mullvad){if(e.P.Ticks-from>15000)throw new Exception("The DNS filter was not paused. Try again.");e.P.Sleep(300);}
 }
 public override void Resume(){
  if(Paused()==0)return;if(!LinuxPlatform.AsRoot("dns-rules",new[]{"resume"},null))throw new Exception("The DNS filter is still paused. Try again.");
  long from=e.P.Ticks;while(Connected && Now()==Places.Mullvad && e.P.Ticks-from<20000)e.P.Sleep(400);
  if(Now()==Places.Mullvad)throw new Exception("The DNS filter did not come back. Lookups still use Mullvad DNS inside the VPN. Choose your DNS provider again.");
 }
 public override JsonObject Info(){
  bool temp;var c=Current(out temp);string now=InRule();long time=e.P.Unix,until=Paused();
  var o=Js.Make(("provider","obscura"),("name","Obscura DNS"),("id",""),("device",""),("encrypted",false),("servers",now??""),("note",""),("pausedUntil",0),("health",now==null?"waiting":"ok"),("relay",""),("over",""),("via",""));
  if(c!=null){
   Dictionary<string,string> s;try{s=Lines(Path.Combine(Run,"dns.state"));}catch(IOException){s=new Dictionary<string,string>();}
   int code;LinuxPlatform.Run(out code,null,"systemctl","is-active","-q","hopscura-dns.service");long at;long.TryParse(At(s,"checked"),out at);
   o["provider"]=c.Provider;o["name"]=c.Name;o["id"]=c.Id;o["device"]=c.Device;o["relay"]=c.Relay;if(c.Next)o["note"]=At(s,"note");
   o["over"]=string.Join(", ",c.Over.Select(DnsList.Of).Where(p=>p!=null).Select(p=>p.Name.Split(',')[0]).Distinct());
   bool ours=now!=null && !Regex.IsMatch(now,@"^(10\.64\.0\.1|100\.64\.0\.\d+)$") && (c.Next || now==string.Join(";",c.Servers));
   string health=now==null?"waiting":code!=0?"stopped":!ours?"applying":At(s,"health")!="" && Math.Abs(time-at*1000)<200000?At(s,"health"):"checking";
   o["health"]=health;if(ours)o["encrypted"]=c.Relay!=""?health!="stopped":now!="" && c.Template!="";         // The relay has no unencrypted path.
  }
  if(until>time && (c!=null || temp)){o["pausedUntil"]=until;o["health"]="paused";o["encrypted"]=false;}
  return o;
 }
 public override bool Works(){for(int i=0;i<6;i++){int code;LinuxPlatform.Run(out code,null,"timeout","6","resolvectl","query","--cache=no","--legend=no","-4","example.com");if(code==0)return true;e.P.Sleep(700);}return false;}
 public override void Lookup(string name){try{System.Net.Dns.GetHostAddresses(name);}catch(SocketException){}}
 public override List<JsonObject> ProviderServers(string token){
  try{
   bool temp;var c=Current(out temp);if(c==null || Now()==Places.Mullvad)return new List<JsonObject>();
   string mine=token.Substring(0,23)+(token[23]=='0'?"1":"0"),name=mine+".dnsleak.am.i.mullvad.net";
   if(!AskEach(e,c,name))e.MeasureDns(Now().Split(';')[0],"",name,2,"");
   e.P.Sleep(1000);return Js.Rows(e.ReadJson("https://am.i.mullvad.net/dnsleak/"+mine));
  }catch(Exception){return new List<JsonObject>();}
 }

 // ---- hopscura-dns-relay.service: answers on this computer only, and only reaches providers through the VPN
 public static void Serve(Platform p){
  string folder=(Environment.GetEnvironmentVariable("RUNTIME_DIRECTORY")??"").Split(':')[0];var up=new List<DnsUpstream>();var via=new List<string>();var c=new Dictionary<string,string>();
  foreach(var line in File.ReadAllLines(Path.Combine(Environment.GetEnvironmentVariable("CREDENTIALS_DIRECTORY")??"","choice"))){
   var x=line.Split('=',2);if(x.Length<2)continue;
   if(x[0]=="up"){var u=x[1].Split('|');up.Add(new DnsUpstream{Key=u[0],Addresses=u[1].Split(','),Tls=u[2],Target=u[3]});}else if(x[0]=="via")via.Add(x[1]);else c[x[0]]=x[1];
  }
  if(up.Count==0)throw new Exception("There is no provider to ask.");
  DnsRelay.Start(Places.Listener,53,up.ToArray(),via.ToArray(),At(c,"mode")=="spread",At(c,"key")==""?new byte[0]:Convert.FromBase64String(c["key"]));
  File.WriteAllText(Path.Combine(folder,"ready"),"");
  var usual=up[0].Addresses;string last="";
  while(true){
   Thread.Sleep(2000);if(At(c,"nextdns")=="")continue;
   string on=Files.TryRead(Path.Combine(Run,"dns.connected"));if(on==last)continue;last=on;
   var near=new List<Edge>();try{near=Edge.Nearest(p);}catch(Exception){}
   // The usual ones stay behind them, for when the nearest stop answering.
   up[0].Addresses=near.Select(x=>x.Ip).Concat(usual).ToArray();File.WriteAllText(Path.Combine(folder,"note"),near.Count>0?string.Join(", ",near.Select(x=>x.Name+" "+x.Ms+" ms")):"usual addresses");
  }
 }
}
}
