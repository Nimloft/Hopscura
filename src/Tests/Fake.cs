using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Hopscura {

// A pretend computer with a pretend Obscura. Every contact with it is a step that can go wrong. Time only passes when somebody waits.
public sealed class FakePlatform:Platform {
 public static JsonObject S(string id,string country,string ip="",string city="x"){return Js.Make(("id",id),("country_code",country),("ip_v4",ip),("city_name",city),("city_code",city.ToLowerInvariant()));}
 public static readonly JsonObject[] Entries={S("AMS-001","nl","8.8.8.8","Amsterdam"),S("AMS-002","nl","8.8.4.4","Amsterdam"),S("LON-001","gb","1.1.1.1","London"),S("LON-002","gb","1.0.0.1","London")};
 public static readonly JsonObject[] Exits={S("old-exit","de"),S("new-exit","fr"),S("other-exit","fr"),S("old-spare","de")};
 public double Seconds;public int Steps,At,Wait,LastWork,Linger;public string Mode="none",Kind="",Fast="",Cancel;
 public List<string> Silent=new List<string>();public int Drops;public string ServiceNow="running",Vpn="connected",Asked="";public JsonObject Exit=Exits[0],Entry=Entries[0];Action next;
 public List<string> Blocks=new List<string>();public List<string> Sent=new List<string>(),Wanted=new List<string>();
 public Dictionary<string,string> Pages=new Dictionary<string,string>();public JsonObject Flags=new JsonObject();
 public DateTime Start=new DateTime(2026,12,21,20,0,0);          // A Monday
 public IWinDns Dns1;public bool Own;public int Filters;public bool KillFails;public string Network="Home";public Adapter Card;public List<string> Running=new List<string>();public Func<string[],int[]> Pinged;public int JobsStarted;public bool Busy;public long[] Moved;
 public bool Pressed {get{return Cancel!=null && File.Exists(Cancel);}}

 public void Step(string kind){
  Steps++;if(kind=="send" || kind=="sample")LastWork=Steps;
  if(Steps==At){Kind=kind;if(Mode.StartsWith("cancel"))File.WriteAllText(Cancel,"");}
  if((Mode=="once" && Steps==At) || (Mode=="lasting" && At>0 && Steps>=At && kind==Kind) || (Mode=="cancel, then stuck" && Steps>At && kind=="send"))throw new Exception("Simulated: "+kind+" failed.");
 }
 public void Settle(){var now=next;next=null;if(now!=null)now();}
 public override DateTime Now {get{return Start.AddSeconds(Seconds);}}
 public override long Ticks {get{return (long)(Seconds*1000);}}
 public override void Sleep(int ms){if(ms>0)Seconds+=ms/1000.0;}
 // Never over the real connection.
 public double? Rate;public override double? Download(string from,int mb){return Rate;} public override double? Upload(string from,int mb){return Rate;}
 public override bool ObscuraInstalled(){return ServiceNow!="missing";}
 public override string Service(){Step("service");return ServiceNow;}
 public override void StartService(){Step("start");ServiceNow="running";}
 public override bool MayControl(){return true;}
 public override string LogFile {get{return "";}}
 public override IWatch Watch(string version){return null;}
 public JsonObject Status(){
  var d=new JsonObject();string id=Exit!=null?Exit.S("id"):Asked;
  if(Exit!=null){d["exit"]=Js.Make(("id",Exit.S("id")),("provider_id",Exit.S("provider_id")==""?Exit.S("id"):Exit.S("provider_id")),("country_code",Exit.S("country_code")),("city_name",Exit.S("city_name")),("city_code",Exit.S("city_code")));d["relay"]=Entry.DeepClone();d["transport"]="quic";}
  if(Vpn=="connecting" && Silent.Contains(Asked) && next==null)d["connectError"]="other";
  if(Auto!=null && Vpn!="disconnected")d["tunnelArgs"]=Js.Make(("exit",Js.Make(("any",new JsonObject()))));
  else if(id!="" && Vpn!="disconnected")d["tunnelArgs"]=Js.Make(("exit",Js.Make(("exit",Js.Make(("id",id))))));
  var vpn=new JsonObject();vpn[Vpn]=d;
  return Js.Make(("vpnStatus",vpn),("version","v"+Steps),("lastExit",Js.Make(("exit",Js.Make(("id","old-exit"))))),("accountId","1234567890123456"),("featureFlagKeys",new[]{"quicFramePadding","postQuantumTunnel","tcpTlsTunnel"}),("featureFlags",Flags));
 }
 public override JsonNode Ask(JsonObject command,int timeoutMs=0){
  string name=command.First().Key;
  if(name=="getStatus"){
   if(ServiceNow!="running")throw new Exception("The Obscura VPN service is not responding.");
   Step("status");if(next!=null && --Wait<0)Settle();return Status();
  }
  Sent.Add(name);
  if(name=="setFeatureFlag"){Flags[command.O(name).S("flag")]=command.O(name).Is("active");return new JsonObject();}
  if(name!="setTunnelArgs")return new JsonObject();
  Step("send");var to=command.O(name);
  if(!to.Is("active")){Drops++;next=()=>{Vpn="disconnected";Exit=null;Entry=null;Asked="";};Wait=1;return new JsonObject();}
  string id=to.O("args").O("exit").O("exit").S("id");
  if(id==""){id=Choice;Auto=Choice;}else Auto=null;
  // As Obscura does: asked for the exit in use, it keeps the entry server it has.
  if(Vpn=="connected" && Exit.S("id")==id && next==null)return new JsonObject();
  var entry=Entries.FirstOrDefault(x=>Blocks.Contains(x.S("ip_v4"))==(Mode=="refused" && id!="old-exit"));
  Action leave=()=>{Vpn="connecting";Exit=null;Entry=null;Asked=id;};Wanted.Add(id);
  // Obscura can stay on the exit from before for a while.
  if(Linger>0 && Vpn=="connected"){next=()=>{leave();Entry=entry;Exit=Exits.First(x=>x.S("id")==id);Vpn="connected";};Wait=Linger;return new JsonObject();}
  leave();
  if(entry==null || Silent.Contains(id) || (Mode=="dead" && id!="old-exit"))next=null;else next=()=>{Vpn="connected";Exit=Exits.FirstOrDefault(x=>x.S("id")==id)??Js.Make(("id",id),("provider_id",id),("country_code","nl"),("city_name","x"),("city_code","x"));Entry=entry;};
  Wait=2;return new JsonObject();
 }
 public override Task<string> Fetch(string url,int ms){
  try{
   Step("list");string page;if(Pages.TryGetValue(url,out page)){if(page==null)throw new Exception("offline");return Task.FromResult(page);}
   if(url.EndsWith("/relays"))return Task.FromResult(Js.Text(Js.Of(Entries)));if(url.EndsWith("/exits2"))return Task.FromResult(Js.Text(Js.Make(("exits",Exits))));
   throw new Exception("No such page: "+url);
  }catch(Exception e){return Task.FromException<string>(e);}
 }
 public Func<string,string> Site;
 public override string Try(string url,string from,AddressFamily family,int connectMs,int ms,Action<double> connected=null){
  if(Site!=null)return Site(url);
  try{Step("sample");}catch(Exception){return null;}
  if(connected!=null)connected(Exit!=null && Exit.S("id")==Fast?10:50);return "loc=FR\n";
 }
 public override string TunnelSource(){Step("adapter");return "10.0.0.2";}
 public override bool TunnelRoute(){return false;}
 public override Adapter Physical(){return Card;}
 public override string NetworkName(){return Network;}
 public string Net1="";public override string Online(){return Net1;}
 public Func<string,int> Code=e=>200;public List<string> Opened=new List<string>();       // What a site answers through an exit.
 public override int SiteCode(string host,string from){Step("sample");Opened.Add(host+" "+Exit.S("id"));return Code(Exit.S("id"));}
 public override List<string> Programs(){return Running;}
 public Action Counted;public override long[] Counters(){if(Counted!=null)Counted();return Moved;}
 public override int[] Ping(string source,string[] targets,int timeoutMs,int parallel){if(Pinged==null)throw new Exception("No direct pings allowed.");return Pinged(targets);}
 // Edited: something else changed the firewall rule. Auto: not null while Obscura chooses the exit itself, and Choice is what it takes.
 public bool Edited;public string Auto,Choice="other-exit";
 public override List<string> SavedBlocks(){if(Edited)throw new RuleEdited();return Blocks.Count==0?null:Blocks.ToList();}
 public override void SetBlocks(List<string> addresses){Step("firewall");Edited=false;Blocks=addresses.ToList();}
 public override List<string> ActiveBlocks(out bool enabled){enabled=Blocks.Count>0;return Blocks;}
 public override bool OwnKillSwitch {get{return Own;}}
 public override int KillSet(bool lan,bool rehearse){if(KillFails && !rehearse)throw new Exception("refused");Step("kill");if(!rehearse)Filters=40;return 40;}
 public override void KillClear(){Step("kill");Filters=0;}
 public override int KillCount(){return Filters;}
 public override DnsBackend Dns(Engine engine){return Dns1==null?(DnsBackend)new NoDns():new WindowsDns(engine,Dns1);}
 public override bool JobBusy(){return Busy;}
 public override void StartJob(){JobsStarted++;}
 public override bool Alive(int pid){return true;}
}

// What Windows does for DNS.
public sealed class FakeWinDns:IWinDns {
 public FakePlatform P;public string Rule1="100.64.0.1";public Dictionary<string,Doh> Doh=new Dictionary<string,Doh>{{"9.9.9.9",new Doh{Template="https://dns.quad9.net/dns-query"}}};
 public bool Exists,On=true,Encrypt=true,Exposed,ServiceSwitches;public string ServiceError="";public Func<string,bool?> Answer=n=>true;public Action Started;
 void Step(string kind){if(P!=null)P.Step(kind);}
 public string Rule(){return Rule1;}
 public void Point(string servers){Step("rule");if(Rule1==null)throw new Exception("not connected");Rule1=servers;}
 public List<string> TunnelServers(){return new List<string>{"100.64.0.1"};}
 public List<string> LanServers(){return new List<string>{"192.168.1.1"};}
 public void Flush(){}
 public bool CanEncrypt {get{return Encrypt;}}
 public Doh Known(string ip){Doh d;return Doh.TryGetValue(ip,out d)?d:null;}
 public void Teach(string ip,Doh how){
  Step("encryption");
  // On the way to another provider, the old one must not be asked in plain text.
  if((how==null || !how.Auto) && Rule1!=null && Rule1.Split(';').Contains(ip))Exposed=true;
  if(how==null)Doh.Remove(ip);else Doh[ip]=how;
 }
 public Dictionary<string,Doh> AllKnown(){return new Dictionary<string,Doh>(Doh);}
 public bool ServiceExists(){return Exists;}public bool ServiceRunning(){return Exists && On;}
 public void StartService(){Step("task");Exists=true;if(Started!=null)Started();}
 public void StopService(){}
 public void RemoveService(){Step("task");Exists=false;}
 public bool? Resolve(string name){return Answer(name);}
}
public sealed class FakeProxy:IProxy {
 public bool Up,Broken;public string Way="",Works="",Log="";
 public bool Running {get{return Up;}}
 public void Start(string[] servers,JsonObject way){Way=way.S("via");Log+=Way+" "+string.Join("+",servers)+" "+way.S("name")+" "+way.S("host")+way.S("path")+";";if(Broken)throw new IOException("no");Up=true;}
 public void Stop(){Up=false;Way="";}
 public bool Answers(string name){return Up && Works.Split(' ').Contains(Way);}
}
}
