using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {

// Which entry servers may be used, and what a connection has to keep to.
public sealed class Rules {
 public string Only="",Exclude="",Entry="",Skip="",ExitCountry="",BaseOnly="",BaseExclude="";
 public bool Split,Strict,Set;                          // Set: made for one connection, so the last three count.
 const string EntryPattern=@"\A[A-Za-z0-9][A-Za-z0-9-]{1,31}\z";
 static bool In(string code,string list){return list.Split(',').Contains(code,StringComparer.OrdinalIgnoreCase);}

 public static Rules Of(JsonObject o){
  if(o==null)return new Rules();
  return new Rules{Only=o.S("only"),Exclude=o.S("exclude"),Entry=o.S("relay"),Skip=o.S("skip"),ExitCountry=o.S("exitCountry"),BaseOnly=o.S("baseOnly"),BaseExclude=o.S("baseExclude"),
   Split=o.Is("split"),Strict=o.Is("strict"),Set=o.IsBool("split")};
 }
 public JsonObject Json(){
  var o=Js.Make(("only",Only),("exclude",Exclude));
  if(Entry!="")o["relay"]=Entry;if(Skip!="")o["skip"]=Skip;
  if(Set){o["split"]=Split;o["strict"]=Strict;o["exitCountry"]=ExitCountry;if(Split){o["baseOnly"]=BaseOnly;o["baseExclude"]=BaseExclude;}}
  return o;
 }
 public Rules Copy(){return (Rules)MemberwiseClone();}
 public bool Limits {get{return Only!="" || Exclude!="" || Entry!="" || Skip!="";}}

 public static Rules Make(string only,string exclude,string entry=""){
  entry=entry??"";
  if(entry!="" && !Regex.IsMatch(entry,EntryPattern))throw new Exception("Not an entry server: '"+entry+"'. Use its id, e.g. BRU-001.");
  var allowed=Countries.Set(only,"Relay countries");var denied=Countries.Set(exclude,"Excluded relays");
  foreach(var code in allowed.Concat(denied)){
   if(Countries.Of(code)==null)throw new Exception("Unknown entry server country: "+code);
   if(allowed.Contains(code) && denied.Contains(code))throw new Exception("An entry server country is both allowed and avoided: "+code);
  }
  return new Rules{Only=string.Join(",",allowed),Exclude=string.Join(",",denied),Entry=entry};
 }
 public bool AllowsCountry(string code){
  code=(code??"").ToUpperInvariant();
  return Regex.IsMatch(code,"^[A-Z]{2}$") && (Only=="" || In(code,Only)) && !In(code,Exclude);
 }
 // Rules can also name one first server, or some to skip for now. The country rules still apply.
 public bool Allows(string id,string country){
  id=id??"";
  if(Skip!="" && In(id,Skip))return false;
  return (Entry=="" || id.Equals(Entry,StringComparison.OrdinalIgnoreCase)) && AllowsCountry(country);
 }
 public bool Allows(JsonNode server){return Allows(server.S("id"),server.S("country_code"));}

 // The country kept apart changes with each exit. Keep the person's own lists, so a later switch does not add up stale ones.
 public Rules Base(){return Split?Make(BaseOnly,BaseExclude,Entry):Make(Only,Exclude,Entry);}
 public static Rules For(Rules from,string country,bool split,bool strict){
  if(!Regex.IsMatch(country??"","^[A-Za-z]{2}$"))throw new Exception("Missing exit country.");
  country=country.ToUpperInvariant();
  var next=Make(from.Only,from.Exclude,from.Entry);
  if(split){
   var allowed=next.Only.Split(',').Where(c=>c!="" && c!=country).ToArray();
   if(next.Only!="" && allowed.Length==0)throw new Exception("No allowed entry server outside "+country+".");
   next=Make(string.Join(",",allowed),from.Exclude+","+country,from.Entry);
   next.BaseOnly=from.Only;next.BaseExclude=from.Exclude;
  }
  next.Split=split;next.Strict=strict;next.ExitCountry=country;next.Set=true;return next;
 }
 // What is wrong with a connection, or "".
 public string Violation(ObscuraState s){
  if(!Allows(s.EntryId,s.EntryCountry))return "Entry mismatch";
  if(Split && (s.ExitCountry=="" || s.EntryCountry.Equals(s.ExitCountry,StringComparison.OrdinalIgnoreCase)))return "Same country";
  if(Strict && !ExitCountry.Equals(s.ExitCountry,StringComparison.OrdinalIgnoreCase))return "Exit country mismatch";
  return "";
 }
 public string Verdict(ObscuraState s,string expected){
  string wrong=Violation(s);if(wrong!="")return wrong;
  if(s.EntryId=="" || s.ExitId=="" || s.EntryCountry=="" || s.ExitCountry=="" || s.Transport=="")return "Incomplete";
  if(expected!="" && s.ExitId!=expected)return "Exit mismatch";
  return expected==""?"No target":"Match";
 }
 // The addresses to block. Throws when the list cannot be trusted or nothing would be left.
 public List<string> Blocks(IEnumerable<JsonObject> servers){
  var allowed=new HashSet<string>();var blocked=new HashSet<string>();
  foreach(var r in servers){
   string ip=r.S("ip_v4");
   if(!Net.Public(ip) || !Regex.IsMatch(r.S("country_code"),"^[A-Za-z]{2}$"))throw new Exception("The list of entry servers is not valid. Firewall unchanged.");
   (Allows(r)?allowed:blocked).Add(ip);
  }
  if(allowed.Count==0 && Entry!="")throw new Exception("Entry server "+Entry+" is not available, or your country rules do not allow it. Choose another. Firewall unchanged.");
  if(allowed.Count==0)throw new Exception("No permitted entry server. Firewall unchanged.");
  if(blocked.Overlaps(allowed))throw new Exception("The list of entry servers contradicts itself. Firewall unchanged.");
  return blocked.ToList();
 }
 // "Find a new entry": the same rules without the server in use and those skipped just before it. Once all have been skipped, it starts over.
 public Rules WithNewEntry(string current,List<JsonObject> servers){
  if(Entry!="")throw new Exception("Your rules always use entry server "+Entry+". Choose another one in the profile, or restore the defaults under Protection > Kill switch.");
  foreach(var skip in new[]{string.Join(",",Skip.Split(',').Append(current).Where(x=>x!="").Distinct()),current}){
   var next=Copy();next.Skip=skip;if(servers.Any(next.Allows))return next;
  }
  throw new Exception("No other entry server fits your rules.");
 }
}

// What Obscura says about itself.
public sealed class ObscuraState {
 public string State="",EntryId="",EntryCity="",EntryCountry="",ExitId="",Server="",ExitCity="",ExitCityCode="",ExitCountry="",Transport="",ConnectError="",Version="";
 public JsonNode TunnelExit,LastExit;
 public bool On {get{return State=="connected";}}
 public static ObscuraState Of(JsonNode status){
  var vpn=status.O("vpnStatus");string state=vpn==null || vpn.Count==0?"":vpn.First().Key;
  if(state!="connected" && state!="connecting" && state!="disconnected")throw new Exception("Unexpected status from the Obscura service. The app may have been updated.");
  var d=vpn.O(state);var entry=d.O("relay");var exit=d.O("exit");
  return new ObscuraState{State=state,EntryId=entry.S("id"),EntryCity=entry.S("city_name"),EntryCountry=entry.S("country_code"),ExitId=exit.S("id"),Server=exit.S("provider_id"),
   ExitCity=exit.S("city_name"),ExitCityCode=exit.S("city_code"),ExitCountry=exit.S("country_code"),Transport=d.S("transport"),ConnectError=d.S("connectError"),Version=status.S("version"),
   TunnelExit=d.O("tunnelArgs")==null?null:d.O("tunnelArgs")["exit"],LastExit=(status as JsonObject)?["lastExit"]};
 }
 public override string ToString(){
  return On?"connected via relay "+EntryId+" ("+EntryCity+") to exit "+Server+" ("+ExitCity+"), "+Transport:State=="connecting"?"connecting"+(ConnectError==""?"":" (last error: "+ConnectError+")"):"disconnected";
 }
}
}
