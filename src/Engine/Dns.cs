using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {

// ---- The providers. The ids are shared with the app (App/Dns.cs) and the Stream Deck settings page.
public sealed class DnsPreset {public string Id,Name,Template,Tls;public string[] Servers;public bool Old;}
public static class DnsList {
 // Control D serves every free filter from the same two addresses. Its per-filter addresses do not all answer over HTTPS.
 static DnsPreset C(string id,string what,bool old=false){
  string k=Regex.Replace(Regex.Replace(id,"^controld-(?=oisd|hagezi)","x-"),"^controld-","");
  return new DnsPreset{Id=id,Name="Control D Free, "+what,Servers=new[]{"76.76.2.11","76.76.10.11"},Template="https://freedns.controld.com/"+k,Tls=k+".freedns.controld.com",Old=old};
 }
 static DnsPreset M(string id,string name,string servers,string tls,string template=null,bool old=false){return new DnsPreset{Id=id,Name=name,Servers=servers.Split(' '),Tls=tls,Template=template??"https://"+tls+"/dns-query",Old=old};}
 public static readonly DnsPreset[] All={
  M("cloudflare","Cloudflare, unfiltered","1.1.1.1 1.0.0.1","cloudflare-dns.com"),
  M("cloudflare-security","Cloudflare, blocks malware","1.1.1.2 1.0.0.2","security.cloudflare-dns.com"),
  M("cloudflare-family","Cloudflare, family filter","1.1.1.3 1.0.0.3","family.cloudflare-dns.com"),
  C("controld-p0","unfiltered"),C("controld-p1","blocks malware"),C("controld-p2","blocks ads and trackers"),C("controld-family","family filter"),
  M("nextdns-free","NextDNS Free, unfiltered","45.90.28.0 45.90.30.0","dns.nextdns.io"),
  M("dnssb","DNS.SB, unfiltered","185.222.222.222 45.11.45.11","dot.sb","https://doh.dns.sb/dns-query"),
  M("adguard-unfiltered","AdGuard DNS, unfiltered","94.140.14.140 94.140.14.141","unfiltered.adguard-dns.com"),
  M("adguard","AdGuard DNS, blocks ads and trackers","94.140.14.14 94.140.15.15","dns.adguard-dns.com"),
  M("adguard-family","AdGuard DNS, family filter","94.140.14.15 94.140.15.16","family.adguard-dns.com"),
  M("quad9","Quad9, blocks malware","9.9.9.9 149.112.112.112","dns.quad9.net"),
  // Offered by 1.1.0. No longer listed, but profiles, schedules and keys that use them keep working.
  C("controld-p3","blocks ads and social media",true),C("controld-oisd-basic","OISD Basic",true),C("controld-oisd","OISD Full",true),C("controld-hagezi-light","Hagezi Light",true),
  C("controld-hagezi-normal","Hagezi Normal",true),C("controld-hagezi-pro","Hagezi Pro",true),C("controld-hagezi-proplus","Hagezi Pro Plus",true),C("controld-hagezi-ultimate","Hagezi Ultimate",true),C("controld-hagezi-tif","Hagezi Threat Intelligence",true),
  M("dns4eu","DNS4EU, blocks malware","86.54.11.1 86.54.11.201","protective.joindns4.eu",null,true),M("dns4eu-noads","DNS4EU, blocks malware and ads","86.54.11.13 86.54.11.213","noads.joindns4.eu",null,true),
  M("dns4eu-child","DNS4EU, child protection filter","86.54.11.12 86.54.11.212","child.joindns4.eu",null,true),M("dns4eu-unfiltered","DNS4EU, unfiltered","86.54.11.100 86.54.11.200","unfiltered.joindns4.eu",null,true)};
 public static DnsPreset Of(string id){return All.FirstOrDefault(x=>x.Id==id);}
 public static readonly string[] Listed=All.Where(x=>!x.Old).Select(x=>x.Id).ToArray();
 public const string Usual="dnssb,cloudflare,controld-p0,adguard-unfiltered";
 // Oblivious DNS: a relay passes on a sealed lookup, so the resolver never learns who asked. Different people run the two.
 public static readonly string[] Relays={"https://odoh-relay.numa.rs/relay|178.104.229.30","https://odoh-relay.sh2o.link/proxy|161.22.44.208"};
 public static DnsUpstream[] Targets(){return new[]{
  new DnsUpstream{Key="Amsterdam",Addresses=new[]{"198.140.141.46"},Target="https://ams01.dnscry.pt/dns-query"},new DnsUpstream{Key="Frankfurt",Addresses=new[]{"45.82.120.61"},Target="https://fra01.dnscry.pt/dns-query"},
  new DnsUpstream{Key="Dusseldorf",Addresses=new[]{"5.175.180.171"},Target="https://dus01.dnscry.pt/dns-query"}};}
 // They look names up from these addresses of their own, each at another company. For the leak check.
 public static IEnumerable<string> TargetsSeen(){return Targets().SelectMany(t=>t.Addresses).Concat(new[]{"2a03:94e3:222b::1032","2a0e:6a80:3:669::","2a0f:6284:4300:101::12a5"});}
 public static bool IsLocal(IEnumerable<string> servers){return servers.Any(s=>Regex.IsMatch(s??"",@"^(10\.(?!64\.0\.1$)|127\.|192\.168\.|172\.(1[6-9]|2[0-9]|3[01])\.|169\.254\.|f[cd]|fe80:|::1$)",RegexOptions.IgnoreCase));}
}

// A choice with the servers and addresses to use. Everything is checked here, because the request comes from a program without
// rights. Custom servers are only ever read from the copy that was approved, so a request can name them but not change them.
public sealed class DnsChoice {
 public string Provider="",Id="",Device="",Template="",Tls="",Name="",Relay="";public string[] Servers=new string[0],Over=new string[0];
 public bool Next {get{return Provider=="nextdns";}}

 public static string[] Spread(Engine e,JsonNode spec){
  string text=spec.S("providers");
  if(text==""){
   // A saved list can name a provider that is no longer offered.
   text=string.Join(",",e.User.Text("DnsSpread").Split(',').Where(x=>DnsList.Listed.Contains(x)));if(!text.Contains(","))text=DnsList.Usual;
  }
  var ids=text.Split(',').Distinct().ToArray();
  if(ids.Length<2 || ids.Length>8)throw new Exception("Choose 2 to 8 DNS providers to spread lookups over.");
  if(ids.Any(x=>!DnsList.Listed.Contains(x)))throw new Exception("Unknown DNS provider.");return ids;
 }
 public static JsonObject CheckCustom(IEnumerable<string> servers,string template){
  var list=servers.Select(s=>(s??"").Trim()).Where(s=>s!="").ToList();if(list.Count==0 || list.Count>4)throw new Exception("Enter one to four DNS server IP addresses.");
  var clean=list.Select(s=>{
   IPAddress ip;if(!Regex.IsMatch(s,@"\A([0-9]{1,3}(\.[0-9]{1,3}){3}|[0-9A-Fa-f:.]*:[0-9A-Fa-f:.]*)\z") || !IPAddress.TryParse(s,out ip))throw new Exception("Not a valid IP address: "+s);
   if(!Os.Win && DnsList.IsLocal(new[]{ip.ToString()}))throw new Exception("Obscura blocks DNS servers on your own network: "+s);return ip.ToString();
  }).ToList();
  template=(template??"").Trim();
  // On Linux lookups use DNS over TLS, so the name alone will do.
  if(!Os.Win && Regex.IsMatch(template,@"\A(?=.{1,253}\z)[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?)+\z"))template="https://"+template+"/dns-query";
  if(template!="" && !Regex.IsMatch(template,@"\Ahttps://[A-Za-z0-9.-]+(:[0-9]{1,5})?/[A-Za-z0-9._~/%?=&{}-]*\z"))throw new Exception(Os.Win?"The DNS over HTTPS address must start with https:// and include a path, e.g. https://host/dns-query":"The DNS over TLS name must look like dns.example.com.");
  return Js.Make(("servers",clean),("template",template));
 }
 static string HostOf(string template){Uri u;return Uri.TryCreate(Regex.Replace(template,@"\{.*$",""),UriKind.Absolute,out u)?u.Host:"";}
 public static DnsChoice Of(Engine e,JsonNode spec){
  string provider=spec.S("provider"),id=spec.S("id").Trim().ToLowerInvariant(),device=Regex.Replace(spec.S("device"),@"[^A-Za-z0-9 \-]","").Trim();if(device.Length>40)device=device.Substring(0,40).Trim();
  var c=new DnsChoice{Provider=provider};
  switch(provider){
   case "obscura":c.Name="Obscura DNS";return c;
   case "nextdns":case "controld":
    bool next=provider=="nextdns";
    if(id==""){
     id=e.User.Text(next?"NextDnsProfile":"ControlDResolver");if(!Regex.IsMatch(id,next?@"\A[0-9a-z]{6}\z":@"\A[a-z0-9]{4,32}\z"))throw new Exception("Add your "+(next?"NextDNS profile":"Control D resolver")+" ID under Protection > DNS first.");
     if(device=="")device=e.User.Text(next?"NextDnsDevice":"ControlDDevice");
    }
    c.Id=id;
    if(next){
     if(!Regex.IsMatch(id,@"\A[0-9a-z]{6}\z"))throw new Exception("A NextDNS profile ID has 6 characters, from my.nextdns.io > Setup.");
     c.Device=device.Replace(" ","--");c.Name="NextDNS";c.Servers=new[]{"45.90.28.0","45.90.30.0"};c.Tls=id+".dns.nextdns.io";c.Template="https://dns.nextdns.io/"+id;
    }else{
     if(!Regex.IsMatch(id,@"\A[a-z0-9]{4,32}\z"))throw new Exception("A Control D resolver ID has only letters and digits, from the endpoint in your Control D dashboard.");
     c.Device=device.Replace(" ","-");c.Name="Control D";c.Servers=new[]{"76.76.2.22","76.76.10.22"};c.Tls=id+".dns.controld.com";c.Template="https://dns.controld.com/"+id;
    }
    if(c.Device!="")c.Template+="/"+c.Device;return c;
   case "custom":
    var saved=e.Machine.Object("DnsCustom");if(saved==null)throw new Exception("Set up your custom DNS servers under Protection > DNS first.");
    var ok=CheckCustom(saved.Arr("servers")==null?new string[0]:saved.Arr("servers").Select(Js.Plain),saved.S("template"));
    c.Name="Custom DNS";c.Servers=ok.Arr("servers").Select(Js.Plain).ToArray();c.Template=ok.S("template");if(c.Template!="")c.Tls=HostOf(c.Template);return c;
   case "spread":c.Over=Spread(e,spec);c.Relay="spread";c.Name="Spread over "+c.Over.Length+" providers";c.Servers=new[]{Places.Listener};return c;
   case "oblivious":c.Relay="oblivious";c.Name="Oblivious DNS";c.Servers=new[]{Places.Listener};return c;
   case "network":
    var lan=e.D.NetworkServers();if(lan.Count==0)throw new Exception("No DNS server found on your network adapter.");c.Name="Your network's DNS";c.Servers=lan.ToArray();return c;
  }
  var p=DnsList.Of(provider);if(p==null)throw new Exception("Unknown DNS provider.");
  c.Name=p.Name;c.Servers=p.Servers;c.Template=p.Template;c.Tls=p.Tls;return c;
 }
 // As it is kept for the service, which starts with nothing else.
 public JsonObject Json(){return Js.Make(("provider",Provider),("name",Name),("id",Id),("device",Device),("servers",Servers),("template",Template),("tls",Tls),("relay",Relay),("over",Over));}
 public static DnsChoice From(JsonObject o){
  Func<string,string[]> list=k=>o.Arr(k)==null?new string[0]:o.Arr(k).Select(Js.Plain).ToArray();
  return new DnsChoice{Provider=o.S("provider"),Name=o.S("name"),Id=o.S("id"),Device=o.S("device"),Servers=list("servers"),Template=o.S("template"),Tls=o.S("tls"),Relay=o.S("relay"),Over=list("over")};
 }
 public bool Same(DnsChoice b){return b!=null && Provider==b.Provider && Relay==b.Relay && Template==b.Template && Over.SequenceEqual(b.Over) && Servers.SequenceEqual(b.Servers);}
 public DnsUpstream[] Upstreams(){
  if(Relay=="oblivious")return DnsList.Targets();
  return Over.Select(DnsList.Of).Select(p=>new DnsUpstream{Key=p.Id,Addresses=p.Servers,Tls=p.Tls}).ToArray();
 }
}

// How a system points lookups at a provider and keeps it that way.
public abstract class DnsBackend {
 // What is set, or null. Temp: only a pause of Obscura's own filters.
 public abstract DnsChoice Current(out bool temp);
 public abstract void Set(DnsChoice c,bool wait);
 public abstract void Remove();
 public abstract void Pause(int minutes);
 public abstract void Resume();
 // After an update, with the service stopped: what was set goes on with the new version. On Linux, install.sh does it.
 public virtual void Again(){}
 public abstract JsonObject Info();
 public abstract bool Works();
 public abstract void Lookup(string name);
 public virtual List<string> NetworkServers(){return new List<string>();}
 // The addresses that lookups really go to, for the leak check.
 public abstract List<string> InUse();
 public virtual void Allowed(string provider,IEnumerable<string> servers){}
 public bool IsLocal(){bool temp;var c=Current(out temp);return c!=null && !temp && (c.Provider=="network" || DnsList.IsLocal(c.Servers.Where(s=>s!=Places.Listener)));}
 // Which servers does the chosen provider really look names up from? They differ from the addresses you configure.
 public virtual List<JsonObject> ProviderServers(string token){return new List<JsonObject>();}
 // When a provider is slow, the relay asks the next one too. So with several, every one of them says which servers it uses.
 protected static bool AskEach(Engine e,DnsChoice c,string name){
  if(c.Relay!="spread")return false;
  System.Threading.Tasks.Parallel.ForEach(c.Upstreams(),u=>{try{e.MeasureDns(u.Addresses[0],u.Tls,name,2,"");}catch(Exception){}});return true;
 }
 // Obscura's own DNS, with a second try. Says what went wrong when neither worked.
 public string Reset(){string why="";for(int i=0;i<2;i++)try{Remove();return "";}catch(Exception e){why=e.Message;}return why;}
}
public sealed class NoDns:DnsBackend {
 static Exception No(){return new Exception("On a Mac, choose your DNS in Obscura's own app.");}
 public override DnsChoice Current(out bool temp){temp=false;return null;}
 public override void Set(DnsChoice c,bool wait){throw No();}
 public override void Remove(){}
 public override void Pause(int minutes){throw No();}
 public override void Resume(){throw No();}
 public override JsonObject Info(){return Js.Make(("provider","obscura"),("name","Obscura DNS"),("health","waiting"));}
 public override bool Works(){try{return System.Net.Dns.GetHostAddresses("example.com").Length>0;}catch(SocketException){return false;}}
 public override void Lookup(string name){try{System.Net.Dns.GetHostAddresses(name);}catch(SocketException){}}
 public override List<string> InUse(){return new List<string>();}
}

public sealed partial class Engine {
 // A profile's DNS, applied once its connection is verified. Returns what went wrong, or "".
 string UseProfileDns(){
  if(R.Dns==null)return "";
  try{var c=DnsChoice.Of(this,R.Dns);if(c.Provider=="obscura"){string why=SameDns(c)?"":D.Reset();if(why!="")Warn("DNS: "+why);return why;}
   D.Allowed(c.Provider,c.Servers);if(!SameDns(c))D.Set(c,false);return "";}catch(Exception e){Warn("DNS: "+e.Message);return e.Message;}
 }
 public bool SameDns(DnsChoice c){bool temp;var now=D.Current(out temp);return c.Provider=="obscura"?now==null && !temp:!temp && c.Same(now);}
 public void SetDns(DnsChoice c,bool wait=true){
  if(c.Provider=="obscura"){string problem=D.Reset();if(problem!="")throw new Exception("Obscura's own DNS could not be put back. Try again. "+problem);Say("Back to Obscura default DNS.","good");return;}
  D.Allowed(c.Provider,c.Servers);D.Set(c,wait);Say("DNS set: "+c.Name,"good");
 }
 void KeepId(DnsChoice c){
  if(c.Next){User.Set("NextDnsProfile",c.Id);User.Set("NextDnsDevice",c.Device);}else if(c.Provider=="controld"){User.Set("ControlDResolver",c.Id);User.Set("ControlDDevice",c.Device);}
  else if(c.Provider=="spread")User.Set("DnsSpread",string.Join(",",c.Over));
 }
 // The app, the keys and the terminal all come through here. "custom" only with rights: the helper refuses it from a request.
 public void DnsAction(string mode,JsonNode spec){
  string text;bool ok=true;spec=spec??new JsonObject();
  switch(mode){
   case "set":case "custom":
    var list=spec.Arr("servers")==null?new string[0]:spec.Arr("servers").Select(Js.Plain).ToArray();D.Allowed(spec.S("provider"),mode=="custom"?list:new string[0]);
    if(mode=="custom"){Machine.Set("DnsCustom",DnsChoice.CheckCustom(list,spec.S("template")));spec=Js.Make(("provider","custom"));}
    var c=DnsChoice.Of(this,spec);SetDns(c);KeepId(c);
    text=c.Provider=="obscura"?"DNS is back to Obscura's own.":"DNS set to "+c.Name+".";
    if(D.Info().S("health")!="waiting"){ok=D.Works();if(!ok)text=c.Name+" is set, but lookups are failing. Choose another provider, or Obscura DNS to restore it.";}else text+=" It applies when Obscura connects.";
    break;
   case "pause":
    int minutes=Regex.IsMatch(spec.S("minutes"),@"\A[0-9]{1,2}\z")?int.Parse(spec.S("minutes")):5;if(minutes<1 || minutes>60)throw new Exception("Pause for 1 to 60 minutes.");
    D.Pause(minutes);text="DNS filter paused for "+minutes+" min.";break;
   case "resume":D.Resume();text="DNS filter is back on.";break;
   case "blocking":Blocking(spec);text="Content blocking saved.";break;
   case "speed":
    var rows=DnsSpeed();foreach(var r in rows)Say("  "+r.S("name").PadRight(16)+(r.N("ms")==null?"-":r.S("ms")+" ms").PadRight(12)+r.S("failed")+" failed");
    var best=rows.FirstOrDefault(r=>r.N("ms")!=null);if(best==null)throw new Exception("No DNS provider answered.");text=best.S("name")+" was fastest at "+best.S("ms")+" ms.";break;
   default:throw new Exception("Unknown DNS action.");
  }
  Changed();Say(text,ok?"good":"warn");Status("dns",("text",text),("ok",ok),("mode",mode));
 }
 // Providers share servers between their filters, so one row each is enough. Straight to each provider, past every DNS setting.
 public List<JsonObject> DnsSpeed(){
  string source=P.TunnelSource();var s=State();string next="45.90.28.0";bool temp;var now=D.Current(out temp);
  if(now!=null && now.Next){string near=D.InUse().FirstOrDefault(x=>Net.Public(x));if(near!=null)next=near;}
  var all=new[]{new[]{"obscura","Obscura DNS",Places.Mullvad,""},new[]{"cloudflare","Cloudflare","1.1.1.1","cloudflare-dns.com"},new[]{"controld","Control D","76.76.2.11","p0.freedns.controld.com"},new[]{"nextdns","NextDNS",next,"dns.nextdns.io"},
   new[]{"dnssb","DNS.SB","185.222.222.222","dot.sb"},new[]{"adguard","AdGuard DNS","94.140.14.14","dns.adguard-dns.com"},new[]{"quad9","Quad9","9.9.9.9","dns.quad9.net"}};
  var rows=new List<JsonObject>();int n=0;const int times=6;
  foreach(var t in all){
   CheckCancel();Status("dnstesting",("visit",++n),("of",all.Length),("name",t[1]));var got=MeasureDns(t[2],t[3],"example.com",times,source);
   var kept=got.Skip(1).ToList();                         // The first lookup can include the provider's own fetch.
   rows.Add(Js.Make(("provider",t[0]),("name",t[1]),("ms",kept.Count>0?Math.Round(Net.Median(kept),1):(object)null),("failed",times-got.Count)));
  }
  rows=rows.OrderBy(r=>r.N("ms")??1e9).ToList();
  User.Set("DnsBenchmark",Js.Make(("time",P.Unix),("city",s.ExitCity),("server",s.Server),("rows",rows)));return rows;
 }
 public Func<string,string,string,int,string,List<double>> MeasureDns=DnsWire.Measure;
}

// Direct lookups, to measure a provider or to learn which servers it uses.
public static class DnsWire {
 public static byte[] Query(string name,int type=1){
  var q=new List<byte>();q.AddRange(System.Security.Cryptography.RandomNumberGenerator.GetBytes(2));q.AddRange(new byte[]{1,0,0,1,0,0,0,0,0,0});
  foreach(var label in name.Split('.')){q.Add((byte)label.Length);q.AddRange(Encoding.ASCII.GetBytes(label));}
  q.AddRange(new byte[]{0,(byte)(type>>8),(byte)type,0,1});return q.ToArray();
 }
 static byte[] Read(Stream s,int n){var b=new byte[n];s.ReadExactly(b);return b;}
 // The time of each lookup in ms, over one connection, which is not counted itself. Fewer than asked for: the rest failed.
 public static List<double> Measure(string server,string tls,string name,int times,string source){
  var got=new List<double>();var from=new IPEndPoint(source==""?IPAddress.Any:IPAddress.Parse(source),0);
  try{
   if(tls==""){
    using(var udp=new UdpClient(from)){
     udp.Client.ReceiveTimeout=3000;udp.Connect(server,53);
     for(int i=0;i<times;i++){var q=Query(name);var clock=System.Diagnostics.Stopwatch.StartNew();udp.Send(q,q.Length);IPEndPoint x=null;byte[] r;do r=udp.Receive(ref x);while(r.Length<2 || r[0]!=q[0] || r[1]!=q[1]);got.Add(clock.Elapsed.TotalMilliseconds);}
    }
    return got;
   }
   using(var tcp=new TcpClient(from){NoDelay=true,ReceiveTimeout=3000,SendTimeout=3000}){
    if(!tcp.ConnectAsync(IPAddress.Parse(server),853).Wait(3000))return got;
    using(var s=new SslStream(tcp.GetStream(),false)){
     s.AuthenticateAsClient(new SslClientAuthenticationOptions{TargetHost=tls,EnabledSslProtocols=SslProtocols.None});
     for(int i=0;i<times;i++){
      var q=Query(name);var frame=new[]{(byte)(q.Length>>8),(byte)q.Length}.Concat(q).ToArray();var clock=System.Diagnostics.Stopwatch.StartNew();
      s.Write(frame);s.Flush();var head=Read(s,2);var r=Read(s,head[0]<<8|head[1]);if(r[0]!=q[0] || r[1]!=q[1])return got;got.Add(clock.Elapsed.TotalMilliseconds);
     }
    }
   }
  }catch(Exception){}
  return got;
 }
}
}
