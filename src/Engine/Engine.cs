using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Hopscura {

// One run of Hopscura's engine: what was asked for, and everything it needs to do it.
public sealed partial class Engine {
 public readonly Platform P;
 public readonly string Data;
 public readonly Values User,Profiles,Machine;
 public string StatusFile="",LogFile="",CancelFile="",ResultFile="",HeartbeatFile="";
 public bool Desktop;                                   // The app asked for it.
 public Action<string,string> Out=(text,color)=>{};     // For the terminal: a line and its colour.
 public Route R=new Route();
 public const string Api="https://v1.api.prod.obscura.net/api",MullvadApi="https://api.mullvad.net/app/v1/relays";
 public DnsBackend D;
 public Engine(Platform p=null,string data=null,string settings=null,string machine=null){
  P=p??Platform.Here;Data=data??Places.Data;User=new Values(settings??Places.Settings);Profiles=new Values(Path.Combine(User.Folder,"profiles"));Machine=new Values(machine??Places.Machine);D=P.Dns(this);
 }
 string InData(string name){return Path.Combine(Data,name);}
 public void Say(string text,string color=""){Out(text,color);}
 public void Warn(string text){Out(text,"warn");}

 // ---- Progress for the app and the keys
 public void Status(string stage,params (string,object)[] data){Status(stage,Js.Make(data));}
 public void Status(string stage,JsonObject data){
  if(LogFile!="")WriteLog(stage,data);
  if(StatusFile=="")return;
  if(Desktop)data["origin"]="desktop";
  data["stage"]=stage;data["time"]=P.Unix;
  try{Files.WriteWhole(StatusFile,Js.Text(data));}catch(IOException){}catch(UnauthorizedAccessException){}
 }
 // The log of a run. It must be safe to share, so it lists what may go in, not what may not: the name of the step, the seconds
 // since the start, and these numbers and yes/no values. Never text, a server, a place, an address or a name.
 static readonly string[] Logged={"round","rounds","of","visit","count","ms","down","up","ok","on","connected","entry","back","measured","enabled","minutes"};
 long logStart=-1;string logLast="";
 void WriteLog(string stage,JsonObject data){
  if(!Regex.IsMatch(stage,@"\A[a-z]{1,14}\z"))return;
  if(logStart<0)logStart=P.Ticks;
  string line="";
  foreach(var name in Logged){
   var v=data[name];if(v==null)continue;
   if(data.IsBool(name))line+=" "+name+"="+(data.Is(name)?"true":"false");
   else if(v.GetValueKind()==System.Text.Json.JsonValueKind.Number)line+=" "+name+"="+data.N(name).Value.ToString("0.##",CultureInfo.InvariantCulture);
  }
  if(Regex.IsMatch(data.S("mode"),@"\A[A-Za-z]{1,14}\z"))line+=" mode="+data.S("mode");
  foreach(var name in new[]{"killError","dnsError"})if(data.S(name)!="")line+=" "+name+"=true";
  line="  "+stage+line;if(line==logLast)return;          // Some steps are reported many times while they wait.
  logLast=line;Append(LogFile,string.Format(CultureInfo.InvariantCulture,"{0,6:0.0}",(P.Ticks-logStart)/1000.0)+line+"\r\n");
 }
 static void Append(string file,string text){try{File.AppendAllText(file,text);}catch(IOException){}catch(UnauthorizedAccessException){}}
 public void LogRaw(string line){if(LogFile!="")Append(LogFile,line+"\r\n");}
 // Where an error happened: its type, the system's code for it and the numbers of the methods it came through, the innermost first.
 // Its text can hold a name, an address or a folder.
 public static string PlaceOf(Exception e){
  while(e.InnerException!=null && (e is AggregateException || e is System.Reflection.TargetInvocationException))e=e.InnerException;
  int code=e is Win32Exception?((Win32Exception)e).NativeErrorCode:e.HResult;
  var at=new StackTrace(e).GetFrames().Select(f=>f.GetMethod()).Where(m=>m!=null && m.Module==typeof(Engine).Module).Select(m=>(m.MetadataToken&0xffffff).ToString()).Take(5).ToArray();
  return Regex.Replace(e.GetType().Name,"[^A-Za-z]","")+" 0x"+code.ToString("x8")+(at.Length==0?"":" at "+string.Join("<",at));
 }
 // The cancel file stops a run. Checked between steps.
 public void CheckCancel(){if(CancelFile!="" && File.Exists(CancelFile))throw new OperationCanceledException("Cancelled.");}
 // Says whether the VPN is up, so that nobody is told a connection was kept when there was none.
 public void SayCancelled(){
  bool up=false;try{up=State().On;}catch(Exception){}bool moved=up && otherExit;otherExit=false;
  Status("cancelled",("connected",up),("moved",moved));Say(moved?"Cancelled. "+Elsewhere:"Cancelled.");
 }

 // ---- Obscura
 public JsonNode ObscuraStatus(){return P.Ask(Js.Make(("getStatus",Js.Make(("knownVersion",null)))));}
 public ObscuraState State(){return ObscuraState.Of(ObscuraStatus());}
 public ObscuraState TryState(){try{return State();}catch(Exception){return null;}}
 // The service can hang while the system starts, and ends up stopped. Only a request to connect starts it again, so one that
 // somebody stopped on purpose stays off until then.
 public void StartService(int seconds=75){
  string is1=P.Service();if(is1=="missing")return;        // What follows says that Obscura is missing.
  if(is1=="running" && TryState()!=null)return;
  if(is1=="disabled")throw new Exception("Obscura's service is disabled in Windows. In the Services app, set 'Obscura VPN Service' to Automatic, then connect again.");
  Status("service");Say("Starting Obscura's service...");
  long from=P.Ticks;int tries=0;string why="";
  while(P.Ticks-from<seconds*1000){
   CheckCancel();string now=P.Service();
   if(now=="running"){if(TryState()!=null)return;}
   else if(now=="stopped"){
    if(tries>=2)break;
    tries++;try{P.StartService();}catch(Exception e){why=" The system said: "+e.GetBaseException().Message;}
   }
   P.Sleep(500);
  }
  throw new Exception("Obscura's service did not start."+why+" Open the Obscura app, or restart this PC.");
 }

 // ---- Lists on the internet. Several that are needed soon are read at the same time.
 readonly Dictionary<string,Task<string>> early=new Dictionary<string,Task<string>>();long earlyAt;
 sealed class Live {public string Text;public long At;}
 readonly Dictionary<string,Live> live=new Dictionary<string,Live>();
 public void ReadAhead(params string[] urls){
  early.Clear();earlyAt=P.Ticks;
  foreach(var u in urls){var t=P.Fetch(u,35000);t.ContinueWith(x=>{var _=x.Exception;},TaskContinuationOptions.OnlyOnFaulted);early[u]=t;}
 }
 public JsonNode ReadJson(string url){string text;return ReadJson(url,false,out text);}
 JsonNode ReadJson(string url,bool haveCopy,out string text){
  int last=haveCopy?1:3,wait=haveCopy?12000:35000;
  for(int attempt=1;;attempt++){
   try{
    Task<string> t;if(early.TryGetValue(url,out t)){early.Remove(url);if(P.Ticks-earlyAt>=120000)t=null;}     // An old one no longer counts as live.
    if(t==null)t=P.Fetch(url,wait);
    try{if(!t.Wait(wait))throw new TimeoutException("The operation has timed out.");}catch(AggregateException e){throw e.GetBaseException();}
    text=t.Result;var made=JsonNode.Parse(text);
    if(url.StartsWith(Api+"/"))live[url]=new Live{Text=text,At=P.Ticks};
    return made;
   }catch(Exception e) when(!(e is OperationCanceledException)){
    if(attempt>=last){
     string why="";try{if(!P.OwnKillSwitch && KillWanted().On && P.KillCount()>0)why=" The kill switch may be blocking it. Turn it off to connect this way.";}catch(Exception){}
     throw new ListException("Cannot read "+url+" - "+e.Message+why,e);
    }
    P.Sleep(attempt*1000);
   }
  }
 }
 public sealed class ListException:Exception {public ListException(string text,Exception inside):base(text,inside){}}
 // A list this run read from the internet less than two minutes ago, or a new one. Never a saved copy.
 public JsonNode ReadRecent(string url){Live had;return live.TryGetValue(url,out had) && P.Ticks-had.At<120000?JsonNode.Parse(had.Text):ReadJson(url);}
 // Lists used to find or name an exit. When the tunnel stops carrying traffic they cannot be read either, so a copy up to 7 days
 // old makes it possible to leave that exit. The firewall and strict mode always read live lists.
 bool offline;
 public JsonNode Catalog(string url,string name){
  string file=Path.Combine(Data,"catalog",name+".json");
  bool have=File.Exists(file) && (P.Now.ToUniversalTime()-File.GetLastWriteTimeUtc(file)).TotalDays<7;
  if(!(have && offline)){
   try{string text;var made=ReadJson(url,have,out text);try{Files.Hold(Path.GetDirectoryName(file));Files.WriteWhole(file,text);}catch(IOException){}catch(UnauthorizedAccessException){}return made;}
   catch(Exception e) when(!(e is OperationCanceledException)){if(!have)throw;offline=true;}
   Warn("The server lists cannot be read now. Using the last saved copy.");
  }
  return JsonNode.Parse(Files.Read(file));
 }
 public List<JsonObject> LiveServers(){return Js.Rows(ReadRecent(Api+"/relays"));}

 // ---- Entry server rules
 public Rules SavedRules(){return Rules.Of(Machine.Object("RelayPolicy"));}
 bool dropSkip,rulesReady;
 // For a new connection. Servers skipped by "Change entry" only count for the connection it made.
 public Rules NextRules(){var r=SavedRules();if(r.Skip!=""){r.Skip="";dropSkip=true;}return r;}
 public sealed class Before {public Rules Rules;public List<string> Blocks;}
 Before rulesBefore;
 // "servers": when they were read already. Nothing can be read while the VPN is down and the kill switch is on.
 // "known": the addresses to block, when going back to earlier rules. Then the servers are not needed either.
 public void SetRules(Rules rules,List<JsonObject> servers=null,List<string> known=null){
  var blocks=new List<string>();
  if(known!=null)blocks=known;
  else if(rules.Limits){blocks=rules.Blocks(servers??LiveServers());CheckCancel();}
  // A rule that something else changed is replaced. Going back then works the addresses out again.
  List<string> prior=null;bool edited=false;try{prior=P.SavedBlocks();}catch(RuleEdited e){edited=true;Warn(e.Message+" Hopscura replaces it.");}
  // What Undo goes back to: the rules before the first change.
  if(rulesBefore==null)rulesBefore=new Before{Rules=SavedRules(),Blocks=edited?null:prior??new List<string>()};
  try{P.SetBlocks(blocks);Machine.Set("RelayPolicy",rules.Json());}
  catch{if(!edited)try{P.SetBlocks(prior??new List<string>());}catch(Exception e){Warn("Going back to the earlier firewall rule failed: "+e.Message);}throw;}
  if(blocks.Count>0 || (prior!=null && prior.Count>0))Say("Firewall: "+blocks.Count+" blocked entry servers. Stays until changed or cleared.");
 }
 void ReadyRules(){
  if(rulesReady)return;
  if(R.Rules.Limits || R.ClearRules || dropSkip)SetRules(R.Rules);
  dropSkip=false;rulesReady=true;
 }
 public JsonObject FirewallReport(){
  var rules=SavedRules();bool enabled;var addresses=P.ActiveBlocks(out enabled);
  var blocked=Js.Rows(ReadJson(Api+"/relays")).Where(r=>addresses.Contains(r.S("ip_v4")) || !rules.Allows(r))
   .Select(r=>Js.Make(("id",r.S("id")),("city",r.S("city_name")),("country",r.S("country_code")),("ip",r.S("ip_v4")),("listed",addresses.Contains(r.S("ip_v4"))))).ToList();
  var info=Js.Make(("blocked",blocked),("addresses",addresses),("enabled",enabled),("time",P.Unix));
  User.Set("FirewallReport",info);
  Say("Hopscura block enabled: "+enabled+". "+addresses.Count+" addresses.");
  foreach(var b in blocked)Say("  "+b.S("id")+"  "+b.S("city")+"  "+b.S("country").ToUpperInvariant()+"  "+b.S("ip")+(b.Is("listed")?"":"  missing"));
  return info;
 }
 public void Firewall(string mode){
  if(mode=="reset"){SetRules(new Rules());User.Set("FirewallReport","{\"blocked\":[],\"addresses\":[],\"enabled\":false}");}
  else if(mode=="inspect" || mode=="refresh"){if(mode=="refresh")SetRules(SavedRules());FirewallReport();}
  else throw new Exception("Unknown firewall action.");
  var report=User.Object("FirewallReport");
  Status("firewall",("text","Firewall: "+mode+" complete"),("enabled",report.Is("enabled")),("count",report.Arr("addresses")==null?0:report.Arr("addresses").Count));
 }

 // ---- Measurements that are kept
 public string RouteFile {get{return InData("routes.ndjson");}}
 // The last 720 latency samples, newest first. The file has one per line, oldest first, so adding one does not write the rest again.
 public List<JsonObject> RouteSamples(int first=720){
  if(!File.Exists(RouteFile))return new List<JsonObject>();
  return Files.TryRead(RouteFile).Split('\n').Reverse().Select(Js.Object).Where(x=>x.L("time")>0).Take(first).ToList();
 }
 public void AddRouteSample(JsonObject sample){
  var file=new FileInfo(RouteFile);
  if(file.Exists && file.Length<=250000){File.AppendAllText(RouteFile,Js.Text(sample)+"\n");return;}
  var keep=RouteSamples(719);keep.Insert(0,sample);keep.Reverse();
  Files.Hold(Data);Files.WriteWhole(RouteFile,string.Join("\n",keep.Select(x=>Js.Text(x)))+"\n");
 }
 public void AddBenchmark(JsonObject sample){User.Set("Benchmarks",Js.Of(new[]{sample}.Concat(User.Rows("Benchmarks").Take(99))));}
 public JsonObject Sample(ObscuraState s,IEnumerable<double?> got){
  var all=got.ToList();var good=all.Where(x=>x!=null).Select(x=>x.Value).ToList();double delta=0;for(int i=1;i<good.Count;i++)delta+=Math.Abs(good[i]-good[i-1]);
  return Js.Make(("time",P.Unix),("relay",s.EntryId),("entry",s.EntryCountry.ToUpperInvariant()),("exit",s.Server),("country",s.ExitCountry.ToUpperInvariant()),("transport",s.Transport),
   ("ms",good.Count>0?Math.Round(Net.Median(good),1):(object)null),("jitter",good.Count>1?Math.Round(delta/(good.Count-1),1):(object)null),("attempts",all.Count),("failed",all.Count-good.Count));
 }
 // One new TCP connection to Cloudflare, forced out through the tunnel. Null when nothing came back.
 public double? TunnelSample(string source){
  double ms=0;string trace=P.Try("https://1.1.1.1/cdn-cgi/trace",source,System.Net.Sockets.AddressFamily.InterNetwork,4000,8000,x=>ms=x);
  return trace==null || ms<=0?(double?)null:ms;
 }
 // The country your own connection is in, from Cloudflare's trace page. Bound to the physical adapter, so it is right while a VPN
 // is connected too. Nothing when that is not possible: the answer would be the exit's country.
 public string IpCountry(){
  string from=null;
  if(P.OwnKillSwitch){if(KillWanted().On)return "";}
  else{var a=P.Physical();if(a==null)return "";from=a.Ip;}
  string trace=P.Try("https://1.1.1.1/cdn-cgi/trace",from,System.Net.Sockets.AddressFamily.InterNetwork,4000,6000);
  var m=Regex.Match(trace??"",@"(?m)^loc=([A-Z]{2})\r?$");string code=m.Success?m.Groups[1].Value:"";
  return code=="" || code=="XX" || code=="T1" || Countries.Of(code)==null?"":code;
 }

 // ---- The timeline: one JSON line per event, only on this computer. No names of networks, programs or profiles, and no addresses.
 public void Event(string kind,JsonObject data){
  if(User.Text("Timeline")=="0")return;
  string path=InData("events.ndjson");data["k"]=kind;data["t"]=P.Unix;
  try{
   var file=new FileInfo(path);if(file.Exists && file.Length>200000)Files.WriteWhole(path,string.Join("\n",File.ReadAllLines(path).TakeLast(500))+"\n");
   File.AppendAllText(path,Js.Text(data)+"\n");
  }catch(IOException){}catch(UnauthorizedAccessException){}
 }
}
}
