using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {

// The exit does not answer, although Obscura got as far as an entry server.
public sealed class SilentExit:Exception {public SilentExit(string text):base(text){}}

public sealed partial class Engine {
 const string IdPattern="^[a-z0-9][a-z0-9-]{2,63}$";
 static JsonObject Exit(string id){return Js.Make(("exit",Js.Make(("id",id))));}
 // The exit id in what Obscura was told to use, or "" for its own choice.
 static string IdIn(JsonNode selector){return selector.O("exit").S("id");}
 static string Chosen(JsonNode selector){string id=IdIn(selector);return id==""?null:id;}

 // Strict mode only goes to an exit that a live list has in the right country.
 void CheckStrict(string id,string country){
  if(!Regex.IsMatch(id??"",IdPattern) || !Regex.IsMatch(country??"","^[A-Za-z]{2}$"))throw new Exception("Strict mode requires a specific exit and country.");
  var found=ReadRecent(Api+"/exits2").Rows("exits").Where(x=>x.S("id")==id).ToList();
  if(found.Count!=1 || !found[0].S("country_code").Equals(country,StringComparison.OrdinalIgnoreCase))throw new Exception("Strict mode blocked exit outside "+country+" or unavailable in the catalog.");
 }
 // "ranked": this exit was checked just now. Reconnecting and going back can carry an old or automatic choice.
 void SetTunnel(JsonNode selector,bool on,bool ranked=false){
  if(on && !ranked){
   var rules=SavedRules();rules.Skip=R.Rules.Skip;        // A new connection no longer skips servers. Going back does.
   if(rules.Strict){
    string id=IdIn(selector);CheckStrict(id,rules.ExitCountry);selector=Exit(id);R.Rules=rules;SetRules(rules);rulesReady=true;
   }
  }
  if(on){ReadyRules();ChangeKey(false);}
  P.Ask(Js.Make(("setTunnelArgs",Js.Make(("args",selector==null?null:Js.Make(("exit",selector))),("active",on)))));
  Machine.Set("ExpectedExit",on?IdIn(selector):"");
 }
 // Waits until Obscura's status is another one than this version, or the time is up. Obscura says so at once.
 void WaitChange(string version,int ms){
  long from=P.Ticks;IWatch watch=null;
  if(version!="")try{watch=P.Watch(version);}catch(Exception){}
  if(watch==null){P.Sleep(Math.Min(250,ms));return;}
  using(watch)watch.Wait(ms);
  P.Sleep((int)(50-(P.Ticks-from)));                      // It can have a lot to say while it connects.
 }
 // id: the exit asked for, or null when Obscura chooses. passing: the exit on the way there. Obscura can still be on it for a moment, or
 // choose it, so that one only counts after five seconds.
 // patience: how many seconds Obscura may report errors before this gives up on an exit that does not answer. 0 is all the time there is.
 ObscuraState WaitOn(string id,int seconds=45,string passing="",int patience=0){
  long from=P.Ticks,failing=-1;string last="";var now=State();
  // Right after asking, this can still be the connection from before. Give Obscura time to start on the new one.
  if(now.On){P.Sleep(500);now=null;}
  do{
   if(now!=null)WaitChange(now.Version,500);
   now=State();
   if(now.On && (id==null?passing=="" || now.ExitId!=passing || P.Ticks-from>5000:now.ExitId==id)){
    if((R.Rules.Split || R.Rules.Strict) && R.Rules.Violation(now)!=""){SetTunnel(null,false);throw new Exception("Country policy mismatch. Disconnect requested.");}
    // Keeping countries apart adds the exit's country to the entry server rules only. The exit counts against the shared rules without it.
    if(R.BothHops!="" && id!=null && !R.Rules.Base().AllowsCountry(now.ExitCountry)){SetTunnel(null,false);throw new Exception("Unapproved or unknown exit country. Disconnect requested.");}
    if(R.Rules.Limits && !R.Rules.Allows(now.EntryId,now.EntryCountry)){SetTunnel(null,false);throw new Exception("Obscura chose an unapproved or unknown entry server. Disconnect requested.");}
    return now;
   }
   if(now.ConnectError!="")last=now.ConnectError;
   CheckCancel();
   // "other" is what Obscura says when the exit itself is silent.
   if(patience>0 && now.State=="connecting" && now.ConnectError=="other"){
    if(failing<0)failing=P.Ticks;else if(P.Ticks-failing>=patience*1000)throw new SilentExit(id+" does not answer.");
   }
  }while(P.Ticks-from<seconds*1000);
  string hint="";try{if(!ObscuraStatus().O("featureFlags").Is("tcpTlsTunnel"))hint=" If this network restricts VPNs, turn on the TCP/TLS tunnel in Settings.";}catch(Exception){}
  throw new Exception("Obscura did not connect"+(id==null?"":" to "+id)+" within "+seconds+" s."+(last==""?"":" Last error: "+last+".")+hint);
 }
 void WaitOff(int seconds=20){
  long from=P.Ticks;ObscuraState now=null;
  do{
   if(now!=null)WaitChange(now.Version,400);
   now=State();
   if(now.State=="disconnected"){
    // Its routes go a moment later. Anything sent before that goes into the closed tunnel and hangs, up to 10 seconds.
    P.Sleep(400);for(int i=0;i<40 && P.TunnelRoute();i++)P.Sleep(50);return;
   }
  }while(P.Ticks-from<seconds*1000);
  throw new Exception("Obscura did not disconnect within "+seconds+" s.");
 }
 // Obscura only looks for another entry server on a new connection. Where the kill switch is Obscura's own, it ends with a disconnect,
 // so there the way is through another exit in the same country. Look that one up first: new rules can stop the connection in use.
 string Detour(ObscuraState now){
  if(!P.OwnKillSwitch || now.State=="disconnected" || now.ExitId=="")return "";
  try{
   var all=Catalog(Api+"/exits2","exits").Rows("exits").Where(x=>x.S("id")!=now.ExitId && !Never().Contains(x.S("id")) && x.S("country_code").Equals(now.ExitCountry,StringComparison.OrdinalIgnoreCase)).ToList();
   return (all.FirstOrDefault(x=>x.S("city_code")==now.ExitCityCode)??all.FirstOrDefault()).S("id");
  }catch(Exception e) when(!(e is OperationCanceledException)){return "";}
 }
 void Leave(string detour){
  if(detour!=""){SetTunnel(Js.Make(("id",detour)).AsSelector(),true,true);WaitOn(detour);return;}
  if(P.OwnKillSwitch)Warn("The VPN has to disconnect for a moment, so programs can use your normal connection until it is back.");
  SetTunnel(null,false);WaitOff();
 }
 // minutes: pause for that long. The monitor connects again after it (Automation.Resume), also when this process ends halfway.
 // signin: for the sign-in page of a Wi-Fi network. Obscura cannot get through before that, so there is often no connection to pause yet.
 public void Disconnect(int minutes=0,bool signin=false){
  // Nothing about a pause may get in the way of disconnecting.
  if(minutes==0)try{User.Delete(PauseName);}catch(Exception){}
  else{
   if(minutes<1 || minutes>1440)throw new Exception("A pause takes 1 to 1440 minutes.");
   var now=State();if(!now.On && !signin)throw new Exception("Connect first. Then the VPN can be paused.");
   // Without a connection: the profile of the last one.
   string made=now.On?MadeWith(now):ProfileNow(User.Object("ActiveProfile").S("profile"));if(!now.On && (made=="" || !Profiles.Has(made)))made=LastProfile();
   var job=made=="" && now.On?SameAgain(now):null;if(job==null)job=Automation.Connect(made,"pause");job["why"]="pause";
   var pause=Js.Make(("until",P.Unix+60000L*minutes),("minutes",minutes),("from",P.Unix),("job",job));if(signin)pause["signin"]=true;User.Set(PauseName,pause);
   // Not disconnected, so nothing is paused.
   try{Disconnected(minutes);}catch(Exception){var s=TryState();if(s!=null && s.State!="disconnected")User.Delete(PauseName);throw;}
   return;
  }
  Disconnected(0);
 }
 public const string PauseName="VpnPause";
 // For the terminal: connect as before the pause, now.
 public void EndPause(){
  var job=User.Object(PauseName).O("job");if(Automation.PausedUntil(this)==0 || (job.S("action")!="connect" && job.S("action")!="connectExit"))throw new Exception("The VPN is not paused.");
  var s=TryState();if(s!=null && s.On){User.Delete(PauseName);throw new Exception("The VPN is on already.");}
  Job.Connect(this,Automation.Back(this,job));
 }
 // Whether the app or Stream Deck runs. Only then does a pause end by itself.
 public bool Watched(){return Math.Abs(P.Unix-Js.Object(Files.TryRead(InData("state.json"))).L("time"))<15000;}
 // Names or codes of cities, to codes. A name can be in two countries, and some have a comma in them.
 public List<string> CityCodes(string typed){
  var all=Catalog(Api+"/exits2","exits").Rows("exits").Select(x=>(Key:Route.City(x.S("country_code"),x.S("city_code")),Name:x.S("city_name"),Land:x.S("country_code").ToUpperInvariant())).Distinct().ToList();
  Func<string,List<string>> find=word=>{
   var hit=all.Where(c=>c.Key.Equals(word,StringComparison.OrdinalIgnoreCase)).ToList();if(hit.Count==0)hit=all.Where(c=>c.Name.Equals(word,StringComparison.OrdinalIgnoreCase)).ToList();
   if(hit.Count==0)hit=all.Where(c=>c.Name.Split(',')[0].Equals(word,StringComparison.OrdinalIgnoreCase)).ToList();
   var keys=hit.Select(c=>c.Key).Distinct().ToList();if(keys.Count>1)throw new Exception("There is more than one "+word+": "+string.Join(", ",hit.Select(c=>c.Key+" ("+Countries.Name(c.Land)+")").Distinct())+". Use the code.");
   return keys;
  };
  var whole=find(typed.Trim());if(whole.Count>0)return whole;
  var codes=new List<string>();
  foreach(var word in typed.Split(',').Select(x=>x.Trim()).Where(x=>x!="")){var one=find(word);if(one.Count==0)throw new Exception("Obscura has no exit in '"+word+"'. Use the name or code of a city, such as Amsterdam or nl-ams.");if(!codes.Contains(one[0]))codes.Add(one[0]);}
  if(codes.Count==0)throw new Exception("Use the name or code of a city, such as Amsterdam or nl-ams.");return codes;
 }
 void Disconnected(int minutes){
  Status("disconnecting");
  try{SetTunnel(null,false);WaitOff();}
  catch(Exception e){
   // Without its service there is no tunnel, so that is disconnected too. Otherwise nobody knows, and the block stays.
   if(P.Service()!="stopped" && P.Service()!="missing")throw new Exception(e.Message+(!P.OwnKillSwitch && KillWanted().On?" The kill switch may still block the internet. Turn it off if you cannot get online.":""));
  }
  try{P.SyncLan(false,Machine);}catch(Exception e){Warn(e.Message);}
  // You asked to disconnect, so normal traffic may flow again. The kill switch returns with the next connection.
  if(!P.OwnKillSwitch && KillWanted().On)try{P.KillClear();}catch(Exception e){throw new Exception("Disconnected, but the kill switch still blocks the internet. Turn it off, or restart Windows. "+e.Message);}
  Say(minutes==0?"Disconnected.":"Paused for "+minutes+(minutes==1?" minute.":" minutes."),"good");
  if(minutes==0)Status("disconnected");else Status("disconnected",("minutes",minutes));
 }
 // The same command the official app sends, but with one specific exit server.
 ObscuraState ConnectTo(string id,string country,int patience=0){
  // Check before changing the rules or interrupting a working tunnel.
  if(R.Strict)CheckStrict(id,country);
  bool again=R.BothHops!="" || R.Separate || R.Strict || R.Rules.Entry!="";
  var before=again || R.Rules.Only!="" || R.Rules.Exclude!=""?State():null;
  string detour=before!=null && before.On && before.ExitId==id?Detour(before):"";
  if(R.Separate || R.Strict){R.Rules=Rules.For(R.Rules.Base(),country,R.Separate,R.Strict);SetRules(R.Rules);rulesReady=true;}
  if(before!=null){
   ReadyRules();before=State();
   // Asking Obscura for the current exit can leave its old entry server in place, also one that is no longer allowed.
   if(before.On && ((again && before.ExitId==id) || !R.Rules.Allows(before.EntryId,before.EntryCountry))){
    // Going to another exit is a new connection already.
    if(!P.OwnKillSwitch || before.ExitId==id)Leave(detour);
   }
  }
  SetTunnel(Js.Make(("id",id)).AsSelector(),true,true);
  return WaitOn(id,patience:patience);
 }

 // ---- Going back
 public sealed class Kept {public bool Active;public JsonNode Selector;public string ExitId="";}
 // Every connection that is asked for starts with this, so the new key of one that failed is not used again.
 Kept Keep(){keyFresh=false;var s=State();return new Kept{Active=s.State!="disconnected",Selector=(s.TunnelExit??s.LastExit)?.DeepClone(),ExitId=s.On?s.ExitId:""};}
 bool putBack;
 void PutBack(Kept was){
  putBack=true;
  try{
   if(was.Active){
    // Strict mode looks an exit up first, which fails without the internet. This one passed before, and the route is checked below.
    bool known=R.Rules.Strict && was.ExitId!="";
    SetTunnel(known?Js.Make(("id",was.ExitId)).AsSelector():was.Selector,true,known);var s=WaitOn(known?was.ExitId:Chosen(was.Selector));P.CloseOutside(Say1);Say("Restored: "+s,"good");
   }else{SetTunnel(null,false);Say("Restored: disconnected, as before.","good");}
  }catch(Exception e){putBack=false;Warn("Could not restore the previous connection: "+e.Message+" Check Obscura.");}
 }
 void Say1(string text){Say(text);}
 // Back to the rules and the connection from before. Needs no internet, and a problem with the rules must not keep the VPN down.
 void Undo(Kept was){
  string cancel=CancelFile;CancelFile="";var route=R;R=R.Copy();
  try{
   var before=rulesBefore;R.Rules=before!=null?before.Rules:SavedRules();
   // The connection from before was made with other choices. Only its own rules count for it.
   R.BothHops="";
   if(before!=null)try{SetRules(R.Rules,null,before.Blocks);}catch(Exception e){Warn("Your earlier entry server rules could not be put back: "+e.Message);}
   rulesReady=true;
   if(was.Active)Status("connecting",("back",true));else Status("disconnecting");
   PutBack(was);
  }finally{CancelFile=cancel;R=route;}
 }
 // After Undo: "" when everything is as it was, otherwise what to tell the person.
 // Where Obscura had chosen the exit itself, it may choose another one now. That is still going back.
 bool otherExit;const string Elsewhere="You are connected again, through an exit that Obscura chose.";
 string UndoProblem(Kept was){
  otherExit=false;
  if(was.Active && was.ExitId=="")return "";              // It was still connecting, so there is nothing to compare with.
  // Going back can end in a disconnect that Obscura has not carried out yet, so the first look would be too early.
  if(!putBack)for(int i=0;i<3;i++){TryState();P.Sleep(400);}
  for(int i=0;i<6;i++){
   var now=TryState();
   if(was.ExitId!=""){if(now!=null && now.On && (now.ExitId==was.ExitId || (putBack && Chosen(was.Selector)==null))){otherExit=now.ExitId!=was.ExitId;return "";}}else if(now!=null && now.State=="disconnected")return "";
   P.Sleep(400);
  }
  return was.ExitId!=""?"Your earlier connection could not be put back. Connect again.":"Hopscura could not disconnect again. Check Obscura.";
 }

 // ---- After every successful connection. Returns a kill switch problem, or "".
 bool keyFresh;
 string Finish(string id){
  keyFresh=false;
  try{P.SyncLan(true,Machine);}catch(Exception e){Warn("Local network access: "+e.Message);}
  P.CloseOutside(Say1);
  try{User.Delete(PauseName);}catch(Exception){}           // Any connection ends a pause.
  try{User.Set("ActiveProfile",Js.Make(("exit",id),("profile",ProfileNow(R.ProfileName)),("hosts",string.Join(",",R.Hosts)),("owned",R.Owned),("chosen",R.ProfileName=="" && (R.Picked || R.Chosen || R.Where=="Local" || R.BothHops!=""))));}catch(Exception){}
  return UseKill();
 }
 // others: what came after it in a ranking. An exit can stop answering for a minute, and Obscura only keeps trying the same one, so the
 // next two get a turn. Without them the person chose this exit, and it is never swapped.
 public void ConnectExit(Route r,Ranked row,List<Ranked> others=null){
  R=r;var x=row.Exit;Say("Connecting to "+x.Name+" ("+x.City+")...");
  Status("connecting",("server",x.Name),("city",x.City),("ms",row.Total));
  var start=P.Now;rulesBefore=null;var was=Keep();ObscuraState s;
  try{
   for(int i=0;;i++){
    bool more=others!=null && i<Math.Min(2,others.Count);
    try{s=ConnectTo(x.Id,x.Code,more?8:0);break;}
    catch(SilentExit e) when(more){
     row=others[i];x=row.Exit;Warn(e.Message+" Trying "+x.Name+" ("+x.City+")...");
     Status("connecting",("server",x.Name),("city",x.City),("ms",row.Total));
    }
   }
  }
  catch(OperationCanceledException){
   Say("Cancelled. Going back to how it was...");Undo(was);string left=UndoProblem(was);
   if(left!="")throw new Exception("Cancelled. "+left);throw;
  }catch(Exception e){
   // Without an earlier connection there is nothing to go back to. Obscura may still get through by itself.
   if(was.ExitId=="")throw;
   var now=TryState();bool kept=now!=null && now.On && now.ExitId==was.ExitId;
   if(kept && rulesBefore==null)throw;                     // It failed before anything was changed.
   Warn(e.Message+" Going back to your earlier connection...");
   if(now!=null && now.On && !kept)try{WaitOff();}catch(Exception){}         // A refused route may still be closing.
   Undo(was);string left=UndoProblem(was);
   bool other=otherExit;otherExit=false;throw new Exception(e.Message+" "+(left!=""?left:other?Elsewhere:"Your earlier connection is back."),e);
  }
  Say("Connected and verified  |  "+s,"good");
  string kill=Finish(x.Id),dns=UseProfileDns();
  Status("connected",("killError",kill),("exit",x.Id),("server",x.Name),("city",x.City),("country",x.Code),("ms",row.Total),("dnsError",dns));
  var race=Race.Last(P.LogFile,start.AddSeconds(-1));if(race!=null)Say("Obscura's entry server race: "+race);
 }
 // One exit by its id: a favourite, or the Stream Deck dial.
 public void ConnectById(Route from,string id){
  if(!Regex.IsMatch(id??"",IdPattern))throw new Exception("'"+id+"' is not an Obscura exit id, e.g. mullvad-nl-ams-wg-005.");
  var r=from;bool companies=r.Hosts.Count>0 || r.Owned;
  if(companies)ReadAhead(Api+"/exits2",MullvadApi);else ReadAhead(Api+"/exits2");
  var all=Catalog(Api+"/exits2","exits").Rows("exits");var x=all.FirstOrDefault(e=>e.S("id")==id);
  // Others in the same country that the choices allow, those in the same city first.
  var never=Never();Func<string,string,List<JsonObject>> nearby=(land,town)=>{
   var ok=companies?Catalog(MullvadApi,"mullvad").O("wireguard").Rows("relays").Where(m=>(!r.Owned || m.Is("owned")) && (r.Hosts.Count==0 || (m.S("provider")!="" && !r.Hosts.Contains(m.S("provider"),StringComparer.OrdinalIgnoreCase)))).Select(m=>m.S("hostname")).ToHashSet():null;
   return all.Where(o=>o.S("id")!=id && !never.Contains(o.S("id")) && Regex.IsMatch(o.S("id"),IdPattern) && o.S("country_code").Equals(land,StringComparison.OrdinalIgnoreCase) && (ok==null || ok.Contains(o.S("provider_id")))).OrderBy(o=>o.S("city_code")==town?0:1).ToList();
  };
  if(x==null){
   // It has left the list. Going back to it after a pause or a program, one nearby is better than staying offline.
   x=r.Back && r.Near!=""?nearby(r.Near.Substring(0,2),r.Near.Substring(3)).FirstOrDefault():null;if(x==null)throw new Exception("Obscura has no exit "+id+".");
   id=x.S("id");Say("Your earlier exit is gone. Going to "+x.S("provider_id")+" instead.");
  }else if(never.Contains(id)){
   if(!r.Back)throw new Exception("You chose never to use "+x.S("provider_id")+". Allow it again under Profiles, or choose another server.");
   // Going back to it after a pause or a program. Staying offline would be worse than another server nearby.
   var near=nearby(x.S("country_code"),x.S("city_code")).FirstOrDefault();
   if(near==null)throw new Exception("You chose never to use "+x.S("provider_id")+", and no other server in "+Countries.Name(x.S("country_code").ToUpperInvariant())+" fits. Choose a new route.");
   x=near;id=x.S("id");Say("Skipping a server you chose never to use. Going to "+x.S("provider_id")+" instead.");
  }
  string code=x.S("country_code").ToUpperInvariant();
  if(r.InheritedCountry!="" && code!=r.InheritedCountry.ToUpperInvariant())throw new Exception("Strict mode blocked exit outside "+r.InheritedCountry+". Choose a new route first.");
  Func<bool> elsewhere=()=>(r.ProfileName!="" || r.Where!="") && r.BothHops=="" && !r.Chosen && (code==r.HomeCode.ToUpperInvariant())!=(r.Where=="Local");
  // The list it was chosen from can go by where the connection really is.
  if(elsewhere())UseIpHome(r);
  if(!Regex.IsMatch(code,"^[A-Z]{2}$") || (r.Chosen && !r.Takes(code,x.S("city_code"))) || r.Exclude.Contains(code) || elsewhere())throw new Exception("Selected exit does not match the route. Refresh the picker.");
  if(companies){
   var servers=Catalog(MullvadApi,"mullvad").O("wireguard").Rows("relays");Net.KnownHosts(r.Hosts,servers);
   var m=servers.FirstOrDefault(s=>s.S("hostname")==x.S("provider_id"));string host=m.S("provider");
   if(r.Owned && !m.Is("owned"))throw new Exception("Mullvad does not own the server of that exit, and your settings allow only servers it owns.");
   if(r.Hosts.Count>0 && (host=="" || r.Hosts.Contains(host,StringComparer.OrdinalIgnoreCase)))throw new Exception("That exit is at "+(host==""?"an unknown hosting company":host)+", and your settings avoid "+string.Join(", ",r.Hosts)+".");
  }
  Func<JsonNode,Ranked> row=o=>new Ranked{Exit=new Server{Id=o.S("id"),Name=o.S("provider_id"),City=o.S("city_name"),Code=code}};
  // Going back without a connection to fall back on: if it is silent, two nearby get a turn.
  List<Ranked> others=null;if(r.Back){var now=TryState();if(now!=null && !now.On)others=nearby(code,x.S("city_code")).Take(2).Select(o=>row(o)).ToList();}
  r.Picked=true;ConnectExit(r,row(x),others!=null && others.Count>0?others:null);
 }
 // Keeps the exit. Obscura only looks for another entry server after a disconnect. If it finds none, the old one is put back.
 public void NewEntry(){
  var before=State();if(!before.On)throw new Exception("Connect first. Then Hopscura can move to another entry server.");
  string id=before.ExitId,killBack="";var rules=SavedRules();keyFresh=false;Status("lists",("entry",true));
  // Everything that needs the internet comes first.
  var list=Js.Rows(ReadJson(Api+"/relays"));var next=rules.WithNewEntry(before.EntryId,list);
  if(rules.Strict)CheckStrict(id,rules.ExitCountry);
  var made=User.Object("ActiveProfile");R=new Route();
  if(made!=null && made.S("exit")==id){R.ProfileName=made.S("profile");R.Hosts=Net.Hosts(made.S("hosts"));R.Owned=made.Is("owned");R.Picked=made.Is("chosen");}      // Kept for the next move.
  CheckCancel();
  Status("connecting",("entry",true),("server",before.Server),("city",before.ExitCity));
  string detour=Detour(before);
  Say("Leaving entry server "+before.EntryId+" ("+before.EntryCity+"). The exit stays "+before.Server+".");
  bool dropped=false;ObscuraState s;
  Func<Rules,ObscuraState> move=to=>{
   R.Rules=to;SetRules(to,list);rulesReady=true;dropped=true;Leave(detour);SetTunnel(Js.Make(("id",id)).AsSelector(),true,true);return WaitOn(id);
  };
  try{s=move(next);}
  catch(Exception e){
   if(!dropped)throw;
   string cancel=CancelFile;CancelFile="";
   try{Status("connecting",("back",true));move(rules);killBack=Finish(id);}
   catch(Exception){throw new Exception("Could not move to another entry server, or go back to the old one. Connect again. "+e.Message);}
   finally{CancelFile=cancel;}
   if(killBack!="")killBack=" The kill switch did not start. "+killBack;
   if(e is OperationCanceledException){if(killBack=="")throw;throw new Exception("Cancelled."+killBack);}
   throw new Exception("Could not move to another entry server, so the old rules are back. "+e.Message+killBack);
  }
  Say("Connected and verified  |  "+s,"good");string kill=Finish(id);
  Status("connected",("entry",true),("killError",kill),("exit",id),("server",s.Server),("city",s.ExitCity),("country",s.ExitCountry.ToUpperInvariant()),("ms",null),("relay",s.EntryId),("relayCity",s.EntryCity));
 }
 public ObscuraState Reconnect(){
  var was=Keep();if(!was.Active){Say("Obscura is disconnected. Changes apply on the next connect.");return null;}
  Say("Reconnecting Obscura...");var rules=SavedRules();var selector=was.Selector;R=new Route{Rules=rules};
  if(rules.Strict){
   // Every check comes first: with the kill switch on, nothing can be looked up while the VPN is down.
   string id=IdIn(selector);CheckStrict(id,rules.ExitCountry);selector=Js.Make(("id",id)).AsSelector();SetRules(rules);rulesReady=true;
  }
  string detour=Detour(State());ReadyRules();CheckCancel();
  string cancel=CancelFile;CancelFile="";                 // From here, going back and going on are the same thing.
  try{
   for(int attempt=1;;attempt++){
    try{
     Leave(detour);SetTunnel(selector?.DeepClone(),true,rules.Strict);var s=WaitOn(Chosen(selector),45,detour);
     P.CloseOutside(Say1);Say("Reconnected: "+s,"good");return s;
    }catch(Exception e){if(attempt>=2)throw new Exception("Obscura could not reconnect. Connect again. "+e.Message);Warn(e.Message+" Trying once more...");}
   }
  }finally{CancelFile=cancel;}
 }
 // Obscura's own last exit, as its app connects.
 public void ConnectLast(){
  StartService();rulesReady=false;rulesBefore=null;R=new Route{Rules=NextRules()};var was=Keep();ObscuraState now;
  if(Never().Contains(IdIn(was.Selector)))throw new Exception("You chose never to use your last exit. Choose another one.");
  try{SetTunnel(was.Selector?.DeepClone(),true);now=WaitOn(null);}
  catch(OperationCanceledException){
   // Obscura goes on connecting until it is told to stop.
   Say("Cancelled. Going back to how it was...");Undo(was);string left=UndoProblem(was);
   if(left!="")throw new Exception("Cancelled. "+left);throw;
  }
  string kill=Finish(now.ExitId);Say("Connected: "+now,"good");
  Status("connected",("killError",kill),("exit",now.ExitId),("server",now.Server),("city",now.ExitCity),("country",now.ExitCountry.ToUpperInvariant()));
 }

 // ---- What a connection was made for
 public const string Mine="My-settings";                    // What the app keeps for connecting without a profile.
 // The one the app shows as the choice. Without one, such as on a new computer, that is My settings.
 public string LastProfile(){string n=ProfileNow(User.Text("LastProfile"));return Regex.IsMatch(n,ProfilePattern) && Profiles.Has(n)?n:Profiles.Has(Mine)?Mine:"";}
 // The profile this connection was made with. The one chosen last if it was made without, or somewhere else.
 public string UsedProfile(ObscuraState s){string n=MadeWith(s);return n!=""?n:LastProfile();}
 // Whether the person chose the place itself, and not through a profile. Of a connection made somewhere else nobody knows, so that counts too.
 public bool ChosenPlace(ObscuraState s){var a=User.Object("ActiveProfile");return a==null || a.S("exit")!=s.ExitId || (MadeWith(s)=="" && a.Is("chosen"));}
 // "" when it was made without a profile, or somewhere else.
 public string MadeWith(ObscuraState s){
  var a=User.Object("ActiveProfile");string n=a==null?"":ProfileNow(a.S("profile"));
  return a!=null && a.S("exit")==s.ExitId && Regex.IsMatch(n,ProfilePattern) && Profiles.Has(n)?n:"";
 }
 // The request that makes this connection again: the same exit, with the rules it has now.
 public JsonObject SameAgain(ObscuraState s){
  if(!Regex.IsMatch(s.ExitId,IdPattern))return null;
  var saved=SavedRules();var own=saved.Base();var a=User.Object("ActiveProfile");
  var job=Js.Make(("action","connectExit"),("exit",s.ExitId),("ownRules",true),("separateCountries",saved.Split),("strictCountries",saved.Strict),("why","programend"),("near",Route.City(s.ExitCountry,s.ExitCityCode)));
  if(own.Limits)foreach(var x in new[]{("relayCountries",own.Only),("excludeRelays",own.Exclude),("entryServer",own.Entry)}){if(x.Item2!="")job[x.Item1]=x.Item2;}
  else job["clearRelayFilter"]=true;
  if(a!=null && a.S("exit")==s.ExitId){if(a.S("hosts")!="")job["excludeHosts"]=a.S("hosts");if(a.Is("owned"))job["ownedOnly"]=true;}
  return job;
 }
 public bool InUse(string name,ObscuraState s){
  var a=User.Object("ActiveProfile");return a!=null && s!=null && s.On && a.S("exit")==s.ExitId && ProfileNow(a.S("profile")).Equals(ProfileNow(name),StringComparison.OrdinalIgnoreCase);
 }

 // ---- An exit test: visits in a changing order, so short-lived changes of the network affect all exits equally
 sealed class Visit {public Server Exit;public List<double> Ms=new List<double>(),Jitter=new List<double>();public int Attempts,Fails;public double? Speed,Median,Swing;public double Loss;}
 public void TestExits(Route r,List<Ranked> rows){
  R=r;int rounds=r.Rounds,mb=r.SpeedMB,per=r.PerVisit;double? best=null;string bestServer=null;
  if(r.Compare){rounds=1;mb=r.CompareSpeed?25:0;per=5;rows=rows.Take(3).ToList();}
  int n=rows.Count;Say("");Say("TEST  |  "+n+" exits x "+rounds+" rounds  |  "+per+" new connections to Cloudflare per visit"+(mb>0?", plus a "+mb+" MB download each in the last round":""),"head");
  Say("Obscura reconnects for every visit, so your connection drops briefly each time. Ctrl+C restores your previous connection.");
  var was=Keep();rulesBefore=null;bool done=false;var stats=rows.ToDictionary(x=>x.Exit.Id,x=>new Visit{Exit=x.Exit});
  try{
   for(int round=1;round<=rounds;round++)for(int i=0;i<n;i++){
    CheckCancel();var row=rows[(i+round-1)%n];var st=stats[row.Exit.Id];
    Say("[Round "+round+"/"+rounds+", "+(i+1)+"/"+n+"] "+row.Exit.Name+" ("+row.Exit.City+")","warn");
    Status("test",("round",round),("rounds",rounds),("visit",i+1),("of",n),("server",row.Exit.Name),("city",row.Exit.City),("best",best),("bestServer",bestServer));
    ObscuraState s;string source;
    try{
     s=ConnectTo(row.Exit.Id,row.Exit.Code);source=P.TunnelSource();double? warm=null;
     for(int w=0;w<3 && warm==null;w++){warm=TunnelSample(source);if(warm==null)P.Sleep(700);}
     if(warm==null)throw new Exception("no traffic got through after connecting");
    }catch(Exception e) when(!(e is OperationCanceledException)){Warn("  visit failed: "+e.Message);st.Attempts+=per;st.Fails+=per;continue;}
    double? prev=null;var got=new List<double?>();
    for(int k=0;k<per;k++){
     st.Attempts++;var ms=TunnelSample(source);got.Add(ms);
     if(ms!=null){st.Ms.Add(ms.Value);if(prev!=null)st.Jitter.Add(Math.Abs(ms.Value-prev.Value));prev=ms;}else st.Fails++;
     P.Sleep(200);
    }
    var after=State();if(!after.On || after.ExitId!=row.Exit.Id || after.EntryId!=s.EntryId)throw new Exception("The Obscura connection changed during the test. Stopping.");
    var sample=Sample(s,got);string speed="";
    if(round==rounds && mb>0){
     st.Speed=P.Download(source,mb);double? up=r.CompareSpeed?P.Upload(source,10):null;sample["down"]=Js.Of(st.Speed);sample["up"]=Js.Of(up);
     speed=st.Speed==null?"  |  speed test failed":"  |  "+st.Speed+" Mbps"+(up==null?"":" down, "+up+" up");
    }
    sample["id"]=s.ExitId;AddBenchmark(sample);Say("  "+string.Join(" ",got.Select(x=>x==null?"fail":x.Value.ToString("F0")))+" ms  |  relay "+s.EntryId+speed);
    if(st.Ms.Count>0){double m=Math.Round(Net.Median(st.Ms));if(best==null || m<best){best=m;bestServer=row.Exit.Name;}}
   }
   CheckCancel();                                          // Cancelled during the last visit. Otherwise the last exit would be kept if it won.
   foreach(var v in stats.Values){v.Median=v.Ms.Count>0?Math.Round(Net.Median(v.Ms),1):(double?)null;v.Swing=v.Jitter.Count>0?Math.Round(v.Jitter.Average(),1):(double?)null;v.Loss=v.Attempts>0?Math.Round(100.0*v.Fails/v.Attempts):100;}
   var usable=stats.Values.Where(v=>v.Median!=null && v.Loss<=10).ToList();if(usable.Count==0)usable=stats.Values.Where(v=>v.Median!=null).ToList();
   if(usable.Count==0)throw new Exception("No exit could be measured.");
   // The lowest median wins. Within 2 ms are ties: then the faster download, then lower jitter. When speed was asked for, speed decides.
   double low=usable.Min(v=>v.Median.Value);var ties=r.CompareSpeed && usable.Any(v=>v.Speed!=null)?usable:usable.Where(v=>v.Median<=low+2).ToList();
   var win=ties.OrderBy(v=>v.Speed==null?0:-v.Speed.Value).ThenBy(v=>v.Median).ThenBy(v=>v.Swing??double.NegativeInfinity).First();
   Say("");Say("Measured through Obscura  ("+rounds+" rounds x "+per+" samples per exit)","head");
   foreach(var v in stats.Values.OrderBy(v=>v.Median??1e9).ThenBy(v=>v.Swing??double.NegativeInfinity))Say("  "+(v.Median==null?"-":v.Median+" ms").PadRight(10)+("±"+(v.Swing==null?"-":v.Swing.ToString())).PadRight(8)+(v.Loss+"% failed").PadRight(13)+(v.Speed==null?"":v.Speed+" Mbps").PadRight(11)+v.Exit.Name+"  "+v.Exit.City+(v==win?"  <<":""));
   var now=State();
   if(!now.On || now.ExitId!=win.Exit.Id){
    Say("Connecting to the winner: "+win.Exit.Name+"...");Status("connecting",("server",win.Exit.Name),("city",win.Exit.City),("ms",Math.Round(win.Median.Value)));now=ConnectTo(win.Exit.Id,win.Exit.Code);
   }
   done=true;string kill=Finish(win.Exit.Id),dns=UseProfileDns();Say("Connected and verified  |  "+now,"good");
   Status("connected",("killError",kill),("exit",win.Exit.Id),("server",win.Exit.Name),("city",win.Exit.City),("country",win.Exit.Code),("ms",Math.Round(win.Median.Value)),("measured",true),("dnsError",dns));
  }catch(Exception e){
   if(done)throw;
   Warn("Test stopped before finishing. Restoring your previous Obscura connection...");Undo(was);string left=UndoProblem(was);
   if(left!="")throw new Exception(e.Message+" "+left);if(!otherExit || e is OperationCanceledException)throw;
   otherExit=false;throw new Exception(e.Message+" "+Elsewhere,e);
  }
 }

 // ---- Servers the person never wants to use. Only Hopscura knows this: Obscura's own app can still choose one.
 public HashSet<string> Never(){return User.Rows("BlockedExits").Take(50).Select(x=>x.S("id")).Where(x=>Regex.IsMatch(x,IdPattern)).ToHashSet();}

 // ---- Another exit for a site that refuses this one
 // 0 is no answer. A site that turns VPNs away mostly says 403, 429 or 451, and a wall in front of a site 5xx.
 public static bool Loads(int code){return code>0 && code<500 && code!=403 && code!=429 && code!=451;}
 bool SiteLoads(string host){
  // Right after connecting, the first lookup can fail.
  for(int i=0;i<2;i++){CheckCancel();int code=P.SiteCode(host,P.TunnelSource());if(code!=0)return Loads(code);P.Sleep(700);}
  return false;
 }
 // Up to five, as different as possible: another company first, then another city. Sites mostly refuse a whole company.
 public static List<Ranked> Varied(List<Ranked> rows,string current,int most=5){
  var left=rows.Where(x=>x.Exit.Id!=current).ToList();var picked=new List<Ranked>();
  while(left.Count>0 && picked.Count<most){
   var next=left.OrderBy(x=>picked.Count(p=>p.Exit.Host==x.Exit.Host)).ThenBy(x=>picked.Count(p=>p.Exit.Code==x.Exit.Code && p.Exit.City==x.Exit.City)).First();picked.Add(next);left.Remove(next);
  }
  return picked;
 }
 // Tries the exit in use, and then others within the same profile. Keeps the first that loads the site, or goes back to where it was.
 // The name of the site goes nowhere but to the site: not into the log, the timeline or the progress.
 public void FindExit(Route from,string host){
  var r=from.Copy();var at=State();if(!at.On)throw new Exception("Connect first. Then Hopscura can try other exits.");
  Status("lists");Say("Trying the site through the exit in use...");
  if(SiteLoads(host)){
   Say("It loads through the exit you have.","good");
   Status("connected",("site",true),("stayed",true),("tried",0),("exit",at.ExitId),("server",at.Server),("city",at.ExitCity),("country",at.ExitCountry.ToUpperInvariant()));return;
  }
  // No direct pings, and enough of them to choose different ones from.
  r.Privacy=true;r.Learned=true;r.Top=60;r.MaxPerCity=2;if(r.ProfileName!="" || r.BothHops!="" || !r.Strict)r.InheritedCountry="";
  bool local=r.Where=="Local";if(r.BothHops!=""){r=UseBothHops(r);local=false;}
  var rows=Varied(Rank(r,local).Best,at.ExitId);if(rows.Count==0)throw new Exception("Your profile has no other exit to try. Your connection has not changed.");
  CheckCancel();R=r;rulesReady=false;rulesBefore=null;var was=Keep();bool done=false;
  try{
   for(int i=0;i<rows.Count;i++){
    CheckCancel();var x=rows[i].Exit;Say("["+(i+1)+"/"+rows.Count+"] "+x.Name+" ("+x.City+")","warn");
    Status("test",("site",true),("visit",i+1),("of",rows.Count),("server",x.Name),("city",x.City));
    ObscuraState s;try{s=ConnectTo(x.Id,x.Code,8);}catch(Exception e) when(!(e is OperationCanceledException)){Warn("  "+e.Message);continue;}
    if(!SiteLoads(host)){Say("  The site does not load here.");continue;}
    CheckCancel();done=true;string kill=Finish(x.Id),dns=UseProfileDns();Say("It loads through "+x.Name+" ("+x.City+").","good");
    Status("connected",("site",true),("tried",i+1),("killError",kill),("exit",x.Id),("server",x.Name),("city",x.City),("country",x.Code),("dnsError",dns));return;
   }
   throw new Exception("The site did not load through "+(rows.Count==1?"the other exit":"any of "+rows.Count+" other exits")+".");
  }catch(Exception e){
   if(done)throw;
   Warn("Going back to your earlier connection...");Undo(was);string left=UndoProblem(was);
   if(left!="")throw new Exception(e.Message+" "+left);if(e is OperationCanceledException)throw;
   bool other=otherExit;otherExit=false;throw new Exception(e.Message+" "+(other?Elsewhere:"Your earlier connection is back."),e);
  }
 }
}
static class Selectors {public static JsonNode AsSelector(this JsonObject id){return Js.Make(("exit",id));}}
}
