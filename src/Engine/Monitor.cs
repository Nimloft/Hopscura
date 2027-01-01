using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {

// How a connection does against its own start.
public sealed class Health {
 public string State="ok",Reason="";public double? Baseline,Recent,Limit;public int Failed,Window;public bool Ready;
 // After at least 8 samples a connection gets a warning for one of two reasons. Null is a failed sample.
 //   loss     3 of the last 5 samples failed
 //   latency  the median of the last 5 is above the limit, counted from the median of the first 3 that worked
 public static Health Of(IList<double?> all,int percent=50,int extra=20){
  var h=new Health{Ready=all.Count>=8};if(all.Count==0)return h;
  var last=all.Skip(all.Count-Math.Min(5,all.Count)).ToList();var ok=last.Where(v=>v!=null).Select(v=>v.Value).ToList();
  h.Window=last.Count;h.Failed=last.Count-ok.Count;if(ok.Count>0)h.Recent=Math.Round(Net.Median(ok));
  var worked=all.Where(v=>v!=null).Select(v=>v.Value).Take(3).ToList();double? limit=null;
  if(worked.Count>=3){double m=Net.Median(worked);limit=m*(1+percent/100.0)+extra;h.Baseline=Math.Round(m);h.Limit=Math.Round(limit.Value);}
  if(!h.Ready)return h;
  if(h.Failed>=3){h.State="slow";h.Reason="loss";}else if(limit!=null && ok.Count>=3 && Net.Median(ok)>limit){h.State="slow";h.Reason="latency";}
  return h;
 }
 // Keeps the last samples and the first three that worked, which are the baseline.
 public static void Add(List<double?> samples,double? ms){
  samples.Add(ms);if(samples.Count<=40)return;
  int worked=0,i=0;for(;i<samples.Count && worked<3;i++){if(samples[i]==null)break;worked++;}
  samples.RemoveAt(i);
 }
 public override string ToString(){return Reason=="loss"?"LOSS: "+Failed+" of the last "+Window+" probes failed":Reason=="latency"?"SLOW: median "+Recent+" ms, limit "+Limit+" ms, baseline "+Baseline+" ms":"ok";}
}

// When a connection counts as slow: baseline + percent + extra ms. There are three choices. Numbers from before 1.7.0 count as the nearest one.
public static class SlowLimit {
 public static readonly string[] Names={"Sensitive","Normal","Relaxed"};
 public static readonly int[][] Levels={new[]{25,10},new[]{50,20},new[]{100,40}};
 static double At30(int[] l){return 30*l[0]/100.0+l[1];}
 public static int Level(string percent,string extra){
  int p,x;var mine=new[]{int.TryParse(percent,out p) && p>=0 && p<=300?p:50,int.TryParse(extra,out x) && x>=5 && x<=500?x:20};
  return Enumerable.Range(0,Levels.Length).OrderBy(i=>Math.Abs(At30(Levels[i])-At30(mine))).ThenBy(i=>i==1?0:1).First();
 }
}
public sealed partial class Engine {
 int[] SlowLimits(){return SlowLimit.Levels[SlowLimit.Level(User.Text("SlowPercent"),User.Text("SlowExtraMs"))];}
 // What changed since the last look. "expected": a Hopscura job did it, and the helper has already written that down.
 public sealed class Seen {public string State="",Server="",Kill="",Health="";public bool Dropped;public long SlowAt;}
 public List<(string,JsonObject)> Changes(Seen seen,string state,string server,string city,string kill,Health q,string blocked,bool expected){
  var all=new List<(string,JsonObject)>();Action<string,(string,object)[]> add=(k,d)=>all.Add((k,Js.Make(d)));
  if(expected)seen.Dropped=false;
  else if(seen.State!=""){
   var here=new (string,object)[]{("server",server),("city",city)};
   if(state=="connecting" && seen.State=="connected" && !seen.Dropped){seen.Dropped=true;add("drop",new (string,object)[]{("server",seen.Server)});}
   else if(state=="connected" && seen.Dropped){seen.Dropped=false;add("back",here);}
   else if(state=="connected" && seen.State=="disconnected")add("on",here);
   else if(state=="connected" && seen.Server!="" && server!=seen.Server)add("moved",here);
   else if(state=="disconnected" && seen.State=="connected"){
    seen.Dropped=false;if(blocked!="")add("strict",new (string,object)[]{("server",seen.Server),("text",blocked)});else add("off",new (string,object)[]{("server",seen.Server)});
   }
   if(kill=="blocking" && seen.Kill!="" && seen.Kill!="blocking")add("blocking",new (string,object)[0]);
  }
  if(state=="connected" || state=="disconnected"){seen.State=state;if(state=="connected")seen.Server=server;}
  seen.Kill=kill;
  // A connection on the edge of the limit would fill the timeline.
  if(q.State=="slow" && seen.Health!="slow" && P.Unix-seen.SlowAt>600000){
   seen.SlowAt=P.Unix;add(q.Reason=="loss"?"loss":"slow",new (string,object)[]{("server",server),("city",city),("ms",q.Recent),("failed",q.Failed),("of",q.Window)});
  }
  seen.Health=q.State;return all;
 }
 // The companies behind both servers, and whether Mullvad owns the exit and runs it from RAM only. From the lists saved last. Empty is unknown.
 public sealed class Hops {public string Entry="",Exit="";public bool? Owned,Ram;}
 public Hops HostsOf(string entry,string server){
  var h=new Hops();if(!Regex.IsMatch(entry,@"\A[A-Za-z0-9-]{2,32}\z") || !Regex.IsMatch(server,@"\A[a-z0-9-]{3,64}\z"))return h;
  h.Entry=Net.EntryHost(Js.Rows(Js.Parse(Files.TryRead(Path.Combine(Data,"catalog","relays.json")))).FirstOrDefault(x=>x.S("id")==entry).S("ip_v4"));
  // The list is long, so only this server's line is read.
  string line=Regex.Match(Files.TryRead(Path.Combine(Data,"catalog","mullvad.json")),"\"hostname\":\\s*\""+server+"\"[^{}]*").Value;
  h.Exit=Regex.Match(line,"\"provider\":\\s*\"([^\"\\\\]{1,40})\"").Groups[1].Value;
  Func<string,bool?> flag=n=>{var m=Regex.Match(line,"\""+n+"\":\\s*(true|false)");return m.Success?m.Groups[1].Value=="true":(bool?)null;};
  h.Owned=flag("owned");h.Ram=flag("stboot");return h;
 }
 // Only names that lead to another profile now. One may be in use again.
 List<JsonObject> RenamedNow(){return User.Rows("Renamed").Take(50).Select(x=>Js.Make(("from",x.S("from")),("to",ProfileNow(x.S("from"))))).Where(x=>x.S("from")!=x.S("to")).ToList();}
 string LinkedProfile(string network){
  if(network=="")return "";var x=User.Rows("Networks").FirstOrDefault(n=>n.S("network")==network && Regex.IsMatch(n.S("profile"),ProfilePattern));return x.S("profile");
 }
 // True when this network already got its profile, also when that has another name since.
 bool Handled(string handled,string network,string binding){
  return handled==network+"|"+binding || (handled.StartsWith(network+"|",StringComparison.Ordinal) && ProfileNow(handled.Substring(network.Length+1)).Equals(ProfileNow(binding),StringComparison.OrdinalIgnoreCase));
 }
 public Action WhenSlow;                                // In the terminal: move to a faster exit, at most every 10 minutes.
 public Func<bool> KeepWatching=()=>true;               // The tests end it here.

 // Obscura's state and the latency through the tunnel, for the app, the keys or a terminal.
 public void Monitor(){
  bool helper=HeartbeatFile!="";const int interval=20;       // seconds between latency samples
  IWatch watch=null;DateTime polledAt=DateTime.MinValue,recorded=DateTime.MinValue,accountTry=DateTime.MinValue,dnsRead=DateTime.MinValue,lastSample=DateTime.MinValue,portSince=DateTime.MinValue;
  string network="",handled="",binding="",blocked="",networkError="",exitId="",lastEntry="",killError="",kill="off",dnsStamp="",opened="",hopsFor="",lastLine="";
  JsonObject dnsInfo=null,options=null;JsonNode dnsBlock=null;var samples=new List<double?>();double? lastMs=null;bool? pingOk=null,wasUp=null;
  var auto=new Automation(this){Send=SendJob};var ledger=new Ledger(User);var seen=new Seen();Hops hops=null;int hopTries=0,port=0,portTries=0;bool inJob=false,lanSeen=true;
  string internet="";DateTime joined=DateTime.MinValue,trying=DateTime.MinValue;
  List<JsonObject> routes=new List<JsonObject>(),benchmarks=new List<JsonObject>(),renamed=new List<JsonObject>();long movedAt=0,movedTotal=-1;var switched=DateTime.MinValue;
  while(KeepWatching()){
   var now=P.Now;
   if(helper && !(File.Exists(HeartbeatFile) && (now-File.GetLastWriteTime(HeartbeatFile)).TotalSeconds<=20)){try{ledger.Save(now);}catch(Exception){}if(watch!=null)watch.Dispose();return;}
   bool polled=helper && (now-polledAt).TotalSeconds>=10;
   if(polled){
    try{routes=RouteSamples(12);benchmarks=User.Rows("Benchmarks").Take(10).ToList();renamed=RenamedNow();}catch(Exception){}
    polledAt=now;
    try{
     // Inside the tunnel the system's word is about the tunnel.
     internet="";if(wasUp!=true)try{internet=P.Online()??"";}catch(Exception){}auto.Look(internet);
     string there=P.NetworkName()??"";if(there!="" && there!=network)joined=now;if(opened=="")opened=there;      // The network at the start. Opening Hopscura again does not end a pause.
     binding=LinkedProfile(there);networkError="";
     if(there=="" && Automation.PausedUntil(this)>0){}       // A moment without a network does not end a pause.
     else if(there=="" || binding=="")handled="";
     // Already connected with it, for example because the app was opened again: nothing to do.
     else if(there==network && !Handled(handled,there,binding)){if(InUse(binding,TryState()) || (opened==there && Automation.PausedUntil(this)>0) || (!auto.Portal(now) && SendJob(Js.Make(("action","connect"),("profile",binding),("why","network")))))handled=there+"|"+binding;}
     // Remember the name of now. Another profile may take the old one later.
     else if(Handled(handled,there,binding))handled=there+"|"+binding;
     network=there;
    }catch(Exception e){networkError=PlaceOf(e);}
   }
   ObscuraState s=null;Exception problem=null;try{s=State();}catch(Exception e){problem=e;}
   bool on=s!=null && s.On;
   if(on){
    var rules=SavedRules();string wrong=rules.Violation(s);
    if(rules.Strict && wrong!=""){
     // The helper checks each newly requested route itself. Let it replace the previous one before judging it here.
     if(!P.JobBusy() && !JobRunning(false))try{
      var latest=State();rules=SavedRules();
      if(latest.On && rules.Strict && rules.Violation(latest)!=""){
       blocked=wrong;SetTunnel(null,false);Status("monitor",("state","disconnecting"),("blocked",blocked),("route",blocked));Warn("Strict mode disconnected the VPN: "+blocked+".");P.Sleep(750);continue;
      }
     }catch(Exception e){problem=e;}
    }else if(wrong=="")blocked="";
    if(s.ExitId!=exitId || lastEntry!=s.EntryId){lastEntry=s.EntryId;exitId=s.ExitId;port=0;portTries=10;samples.Clear();lastMs=null;lastSample=DateTime.MinValue;}
    if((now-lastSample).TotalSeconds>=interval){
     lastSample=now;double? ms=null;pingOk=null;long began=P.Ticks;
     try{string source=P.TunnelSource();ms=TunnelSample(source);if(ms!=null)ms=Math.Round(ms.Value);pingOk=P.Ping(source,new[]{"1.1.1.1"},1200,1)[0]>=0;}catch(Exception){}
     // The VPN can move while this waits for an answer. Then the reading is of neither server, and what was read before is old.
     if(P.Ticks-began>300)try{var then=State();if(then.ExitId!=s.ExitId || then.EntryId!=s.EntryId){lastSample=DateTime.MinValue;continue;}}catch(Exception){}
     Health.Add(samples,ms);lastMs=ms;
    }
   }else{exitId="";samples.Clear();lastMs=null;}
   // Reading DNS and Obscura's settings takes a moment, so only every 10 s or right after a change.
   try{
    string stamp=Machine.Text("DnsChanged");
    if(stamp!=dnsStamp || (now-dnsRead).TotalSeconds>=10){
     dnsStamp=stamp;dnsRead=now;dnsInfo=D.Info();var own=ObscuraStatus();dnsBlock=own.O("dnsContentBlock");options=ObscuraOptions(own);
     if(helper && on && RefreshAccount(own,accountTry))accountTry=now;
    }
   }catch(Exception){}
   // Worked out every time, so a changed limit applies at once.
   var limits=SlowLimits();var q=Health.Of(samples,limits[0],limits[1]);
   var data=Js.Make(("state",s==null?"unknown":s.State),("slowPercent",limits[0]),("slowExtraMs",limits[1]),("health",q.State),("reason",q.Reason),("baseline",q.Baseline),("recent",q.Recent),("limit",q.Limit),("failedProbes",q.Failed),("probeWindow",q.Window),("ready",q.Ready));
   bool job=helper && JobRunning(true),wasIn=inJob;inJob=helper && JobRunning(false);
   // A job may reconnect to the same servers on another port. Then only a choice made since it started counts.
   if(inJob){portTries=10;if(!wasIn)portSince=now;}
   if(helper && s!=null){if(on && wasUp==false && !job)P.CloseOutside(Say1);wasUp=on;}      // Made elsewhere, or by Obscura itself after a drop. A job does this itself.
   if(helper)try{
    string vpn=s==null?"":s.State;kill=KillState(vpn);
    // Also covers a connection made in the official app, and the first one after a restart.
    if(!P.OwnKillSwitch){
     if(kill=="ready" && on && !job){killError=UseKill();kill=KillState(vpn);}
     if((kill=="on" || kill=="blocking") && !KillWanted().On){P.KillClear();kill="off";}
    }
    if(kill!="ready")killError="";
   }catch(Exception e){killError=e.Message;}
   data["killSwitch"]=kill;data["killError"]=killError;data["network"]=network;data["networkProfile"]=binding;data["networkError"]=networkError;data["blocked"]=blocked;
   data["dns"]=Js.Of(dnsInfo);data["dnsBlock"]=Js.Of(dnsBlock);data["obscura"]=Js.Of(options);data["routes"]=Js.Of(routes);data["benchmarks"]=Js.Of(benchmarks);data["renamed"]=Js.Of(renamed);
   string service="";
   if(problem!=null){
    data["text"]=problem.Message;data["errorAt"]=PlaceOf(problem);string is1="";try{is1=P.Service();}catch(Exception){}
    if(is1=="missing")data["missing"]=true;else if(is1=="starting")data["text"]="Obscura's service is starting.";
    else if(is1=="stopped"){service="stopped";data["service"]=service;data["text"]=Os.Win?"Its Windows service has stopped. Connect starts it.":"Obscura's service has stopped. Start it with: sudo systemctl start obscura";}
   }
   if(s!=null && s.ConnectError!="")data["connectError"]=s.ConnectError;
   string route="";long[] moved=null;
   if(exitId!=""){
    data["exit"]=exitId;data["server"]=s.Server;data["city"]=s.ExitCity;data["country"]=s.ExitCountry.ToUpperInvariant();data["relay"]=s.EntryId;data["relayCity"]=s.EntryCity;data["relayCountry"]=s.EntryCountry.ToUpperInvariant();data["transport"]=s.Transport;
    // A few times while something is unknown: the lists may not have been saved yet.
    string pair=s.EntryId+">"+s.Server;if(hopsFor!=pair){hopsFor=pair;hops=null;hopTries=0;}
    if(hops==null || (polled && hopTries<6 && (hops.Entry=="" || hops.Exit==""))){hopTries++;hops=HostsOf(s.EntryId,s.Server);}
    data["relayHost"]=hops.Entry;data["exitHost"]=hops.Exit;if(hops.Owned!=null)data["exitOwned"]=hops.Owned.Value;if(hops.Ram!=null)data["exitRam"]=hops.Ram.Value;
    try{route=SavedRules().Verdict(s,Machine.Text("ExpectedExit"));}catch(Exception){route="Incomplete";}
    data["route"]=route;data["sampleAt"]=new DateTimeOffset(lastSample).ToUnixTimeMilliseconds();if(pingOk!=null)data["ping"]=pingOk.Value;
    try{moved=P.Counters();if(moved!=null){data["rx"]=moved[0];data["tx"]=moved[1];}}catch(Exception){}
    data["ms"]=Js.Of(lastMs);data["samples"]=samples.Count;
    if(lastSample!=recorded)try{recorded=lastSample;AddRouteSample(Sample(s,new[]{lastMs}));ledger.Add(s.Server,lastMs,now);}catch(Exception e){data["historyError"]=PlaceOf(e);}
   }
   // The port is only in Obscura's log, which can be a moment behind. Look a few times after connecting, then stop.
   if(exitId!="" && helper && !inJob && portTries>0){
    portTries--;if(portTries==0 && port==0)portSince=DateTime.MinValue;
    try{var race=Race.Last(P.LogFile,portSince);if(race!=null && race.Port>0 && race.Chosen==lastEntry){port=race.Port;portTries=0;KeepTimes(race);}}catch(Exception){}
   }
   if(exitId!="" && port>0)data["port"]=port;
   if(polled && s!=null && !job){
    try{ChangeKey(true);}catch(Exception){}
    // Follows the computer to another network, and clears up after a connection that ended elsewhere.
    try{bool lan=P.LanAccess(Machine);if(lan || lanSeen){P.SyncLan(on,Machine);lanSeen=lan;}}catch(Exception e){data["lanError"]=PlaceOf(e);}
   }
   if(helper){
    string server=data.S("server"),city=data.S("city");
    try{ledger.Moment(now,s==null?"":s.State,server,job || blocked!="");if((now-ledger.Saved).TotalSeconds>=60)ledger.Save(now);}catch(Exception e){data["historyError"]=PlaceOf(e);}
    double? bits=null;
    if(moved!=null){long total=moved[0]+moved[1],at=P.Ticks;if(movedTotal>=0 && at>movedAt && total>=movedTotal)bits=8000.0*(total-movedTotal)/(at-movedAt);movedAt=at;movedTotal=total;}else movedTotal=-1;
    if(!job)try{
     auto.Resume(s,service);
     if(s!=null){
      if(polled){auto.Schedule(s,dnsInfo.S("provider"),now);auto.Trust(network,s,binding);auto.Guard(network,s,"",now,binding);}
      auto.Programs(s,bits,now);auto.Slow(s,q,bits,now);auto.Rotate(s,bits,now);
     }else if(polled){
      // Connecting starts the service.
      if(service=="stopped")auto.Schedule(null,dnsInfo.S("provider"),now);
      if(service=="stopped")auto.Trust(network,null,binding);
      auto.Guard(network,null,service,now,binding);
     }
    }catch(Exception e){data["autoError"]=PlaceOf(e);}
    if(s!=null)foreach(var x in Changes(seen,s.State,server,city,kill,q,blocked,job))Event(x.Item1,x.Item2);
    // For the app's notification. Not while a job runs, and not after someone disconnected.
    data["dropped"]=seen.Dropped || (service=="stopped" && seen.State=="connected" && !job);
    long paused=on?0:Automation.PausedUntil(this);if(paused>0)data["pausedUntil"]=paused;if(auto.PauseFailed)data["pauseFailed"]=true;
    // "yes" is the system's own word. "maybe": on a network just joined Obscura cannot get through, and the system does not see the internet either.
    if(s==null || s.State!="connecting")trying=DateTime.MinValue;else if(trying==DateTime.MinValue)trying=now;
    if(!on && paused==0)data["signIn"]=internet=="portal"?"yes":network!="" && internet!="full" && trying!=DateTime.MinValue && (now-trying).TotalSeconds>=20 && (now-joined).TotalMinutes<15?"maybe":"";
    if(auto.ToldAt>0){data["told"]=auto.Told;data["toldAt"]=auto.ToldAt;}
    data["rotateAt"]=Js.Of(auto.RotateAt);data["offer"]=Js.Of(auto.Offer);data["autoNote"]=auto.Note;data["autoNoteAt"]=auto.NoteAt;
   }
   Status("monitor",data);
   string line=s==null?"Obscura: "+problem.Message:exitId!=""?s.State+" to "+s.Server+" ("+s.ExitCity+") via "+s.EntryId+" ("+s.EntryCountry.ToUpperInvariant()+")  |  "+s.Transport+"  |  "+route+"  |  "+(lastMs==null?"-":lastMs.ToString())+" ms  |  "+q:s.ToString();
   if(line!=lastLine){Say(now.ToString("HH:mm:ss")+"  "+line,q.State=="slow"?"warn":"");lastLine=line;}
   if(WhenSlow!=null && on && q.State=="slow" && (now-switched).TotalMinutes>=10){switched=now;Say(q+". Switching to the fastest exit...","warn");try{WhenSlow();}catch(OperationCanceledException){}catch(Exception e){Warn(e.Message);}}
   bool calm=s!=null && s.Version!="" && s.State!="connecting" && !job && !inJob && !(exitId!="" && port==0 && portTries>0) && !auto.Waiting && !(kill=="ready" && on) && !(auto.RotateAt!=null && auto.RotateAt-P.Unix<600000);
   if(helper && calm)watch=Rest(watch,s.Version,3000);
   else{if(watch!=null){watch.Dispose();watch=null;}P.Sleep(1000);}
  }
  if(watch!=null)watch.Dispose();
 }
 // Rests until Obscura reports a change, a Hopscura job starts or the time is up. Returns the request if it is still open.
 IWatch Rest(IWatch watch,string version,int ms){
  if(watch!=null && watch.Version!=version){watch.Dispose();watch=null;}
  if(watch==null)try{watch=P.Watch(version);}catch(Exception){}
  if(watch==null){P.Sleep(1000);return null;}
  string run=InData("run.json");var was=File.GetLastWriteTimeUtc(run);long from=P.Ticks;
  while(P.Ticks-from<ms){
   bool answered;try{answered=watch.Wait(250);}catch(Exception){answered=true;}
   if(answered){watch.Dispose();P.Sleep((int)(1000-watch.Age));return null;}      // Never more than once a second, however often Obscura has something to say.
   if(File.GetLastWriteTimeUtc(run)!=was)break;
  }
  return watch;
 }

 // ---- Where traffic and lookups come out, with Mullvad's own check (am.i.mullvad.net)
 // none: nothing answers over IPv6. vpn: it leaves through Mullvad. leak: it leaves some other way.
 public string Ipv6Path(){
  var six=System.Net.Sockets.AddressFamily.InterNetworkV6;
  if(P.Try("https://[2606:4700:4700::1111]/cdn-cgi/trace",null,six,5000,5000)==null)return "none";
  // IPv6 works, so the test site must answer before anything can be said. It sometimes does not at first.
  for(int i=0;i<3;i++){
   if(i>0){Say("The IPv6 test did not answer. Trying again...");P.Sleep(2000);}
   CheckCancel();var me=Js.Object(P.Try("https://ipv6.am.i.mullvad.net/json",null,six,8000,8000));if(me.S("ip")!="")return me.Is("mullvad_exit_ip")?"vpn":"leak";
  }
  return "unknown";
 }
 // The DNS servers the test site saw. It has no page for a test it saw no lookup of, which is so for some exits every time.
 List<JsonObject> SeenDns(string token){
  try{return Js.Rows(ReadJson("https://am.i.mullvad.net/dnsleak/"+token));}
  catch(ListException e){var h=e.InnerException as System.Net.Http.HttpRequestException;if(h!=null && h.StatusCode==System.Net.HttpStatusCode.NotFound)return new List<JsonObject>();throw;}
 }
 public void LeakCheck(bool brief){
  Say("Checking where your traffic and DNS lookups come out (am.i.mullvad.net)...");
  if(brief && !State().On)throw new Exception("Connect first");
  var me=ReadJson("https://am.i.mullvad.net/json");string token=Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
  // The random name is unique, so no cache can answer it.
  for(int i=0;i<2;i++)D.Lookup(token+".dnsleak.am.i.mullvad.net");
  P.Sleep(1000);var found=SeenDns(token);var s=P.MayControl()?TryState():null;
  // DNS servers you chose: the ones in use, plus those the chosen provider really looks names up from.
  var chosen=D.InUse();var next=Js.Object(P.Try("https://test.nextdns.io",null,System.Net.Sockets.AddressFamily.Unspecified,5000,10000));if(next.S("status")=="ok")chosen.Add(next.S("destIP"));
  var provider=D.ProviderServers(token);var companies=provider.Select(x=>x.S("organization")).Where(x=>x!="").Distinct().ToList();chosen.AddRange(provider.Select(x=>x.S("ip")));
  // When an oblivious server is slow, the next one is asked too, so all of them may be seen.
  bool temp;var set=D.Current(out temp);if(set!=null && !temp && set.Relay=="oblivious")chosen.AddRange(DnsList.TargetsSeen());
  bool exitOk=me.Is("mullvad_exit_ip");
  Say("");Say("Traffic  "+me.S("ip")+"  "+me.S("city")+", "+me.S("country")+"  |  "+(exitOk?"Mullvad exit "+me.S("mullvad_exit_ip_hostname"):"not a Mullvad exit"),exitOk?"good":"warn");
  if(found.Count==0)Warn("DNS: no lookup reached the test server, so DNS could not be checked.");
  var strange=new List<string>();
  foreach(var r in found){
   bool mine=r.Is("mullvad_dns") || chosen.Contains(r.S("ip")) || (r.S("organization")!="" && companies.Contains(r.S("organization")));if(!mine)strange.Add(r.S("ip"));
   Say("DNS      "+r.S("ip")+"  "+r.S("city")+", "+r.S("country")+"  |  "+(r.Is("mullvad_dns")?"Mullvad DNS "+r.S("mullvad_dns_hostname"):mine?"your chosen DNS, "+r.S("organization"):"not Mullvad DNS, "+r.S("organization")),mine?"good":"warn");
  }
  bool dnsOk=found.Count>0 && strange.Count==0;string six=Ipv6Path(),now=D.Info().S("provider");
  Say("IPv6     "+(six=="none"?"no route, so nothing can leak":six=="vpn"?"through the VPN":six=="leak"?"NOT through the VPN":"could not be checked"),six=="none" || six=="vpn"?"good":"warn");
  if(s!=null && !s.On)Say("Obscura is not connected, so traffic goes out directly. That is expected.");
  else if(!exitOk)Say("Traffic is NOT going through the VPN.","bad");
  else if(six=="leak")Say("IPv6 traffic leaves outside the VPN. "+(P.OwnKillSwitch?"Obscura should block that, so reconnect and check again.":"Turn IPv6 off for your network adapter, or turn on the kill switch."),"bad");
  else if(dnsOk && six=="unknown")Say("Traffic and DNS go through the VPN. IPv6 works here but could not be checked, so run the check again.","warn");
  else if(dnsOk)Say("No leaks: traffic goes through the VPN, and DNS goes to Mullvad DNS or the DNS you chose.","good");
  else if(found.Count>0 && now=="network")Say("Traffic goes through the VPN. DNS goes to your own network, outside the VPN, as you chose.","warn");
  else if(found.Count>0 && now!="obscura" && provider.Count==0)Say("Traffic goes through the VPN. The DNS servers seen could not be matched to your custom DNS provider, so check them above.","warn");
  else if(found.Count>0)Say("Traffic goes through the VPN, but DNS lookups also reach "+string.Join(", ",strange)+", which is neither Mullvad DNS nor DNS you chose. This may be a DNS leak.","bad");
  // For the app and the keys, without addresses.
  Status("leak",("mullvad",exitOk),("dnsOk",dnsOk),("ipv6",six),("checked",found.Count),("connected",s!=null && s.On),("exit",s==null?"":s.ExitId));
 }
}
}
