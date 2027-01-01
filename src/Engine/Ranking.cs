using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hopscura {

public sealed class Server {
 public string Id="",Name="",City="",Code="",Ip="",Host="";public double[] Place;public bool Owned,Ram;public double? Ping;public int Replies;
}
public sealed class Ranked {public Server Exit;public double? Total,Leg;public double Km=double.PositiveInfinity,Score;public string Via="";}
public sealed class Ranking {public List<Ranked> Best;public Server Entry;}

public sealed partial class Engine {
 static double[] PlaceIn(JsonNode mullvad,string country,string city){
  var at=mullvad.O("locations").O((country+"-"+city).ToLowerInvariant());return at==null || at.N("latitude")==null || at.N("longitude")==null?null:new[]{at.N("latitude").Value,at.N("longitude").Value};
 }
 // Skips exits that were slow in the last 30 minutes, unless that would leave none. Mixes in how each exit did before.
 public static List<Ranked> LearnedOrder(List<Ranked> rows,JsonObject servers,long now,Dictionary<string,HourScore> hours){
  var known=new Dictionary<string,JsonNode>(StringComparer.OrdinalIgnoreCase);
  if(servers!=null)foreach(var x in servers)if(Regex.IsMatch(x.Key,"^[a-z0-9-]{3,64}$",RegexOptions.IgnoreCase))known[x.Key]=x.Value;
  Func<Ranked,JsonNode> stat=r=>{JsonNode v;return known.TryGetValue(r.Exit.Id,out v)?v:null;};
  Func<Ranked,bool> resting=r=>stat(r).L("until")>now;
  bool skip=rows.Any(r=>!resting(r));var kept=new List<Ranked>();
  foreach(var r in rows){
   var s=stat(r);if(skip && resting(r))continue;
   double score=r.Total??double.PositiveInfinity;double avg=s.N("avg")??0;
   if(s!=null && s.L("count")>=3 && now-s.L("last")<604800000 && avg>0)score=r.Total==null?avg:.65*score+.35*avg;
   // This time of day says more than the overall average.
   HourScore part;if(r.Exit.Name!="" && hours!=null && hours.TryGetValue(r.Exit.Name,out part))score=r.Total!=null?.65*r.Total.Value+.35*part.Ms:part.Busy?double.PositiveInfinity:part.Ms;
   r.Score=score;kept.Add(r);
  }
  return kept;
 }
 // "Change exit": leave out the current exit and those measured in the last 30 minutes, as long as something is left.
 // When all have been used, take those used longest ago. Otherwise a small city would swap between its two fastest.
 public static List<Server> NewExits(List<Server> exits,string current,IEnumerable<JsonObject> samples,long now,bool sameCity){
  var used=new Dictionary<string,long>();
  foreach(var s in samples){long t;used.TryGetValue(s.S("exit"),out t);if(s.L("time")>t)used[s.S("exit")]=s.L("time");}
  Func<Server,long> at=x=>{long t;return used.TryGetValue(x.Name,out t)?t:0;};
  var others=exits.Where(x=>x.Name!=current).ToList();if(others.Count==0)return exits;
  var fresh=others.Where(x=>at(x)<=now-1800000).ToList();
  return fresh.Count>0?fresh:others.OrderBy(at).Take(sameCity?1:3).ToList();
 }
 // After two rounds of pings: the addresses that can still win. The other exits are too far away, or missed too many pings to count.
 // Far more stay than are ever shown: the nearest exits, the best ones of each of the nearest cities, and those with a history.
 public static List<string> PingTargets(List<Server> entries,List<Server> exits,Dictionary<string,List<int>> got,int least,HashSet<string> known,int top,int perCity){
  Func<Server,bool> alive=x=>got[x.Ip].Count>0 && got[x.Ip].Count>=least;
  var near=exits.Where(alive).OrderBy(x=>got[x.Ip].Min()).ToList();var cities=new Dictionary<string,int[]>();var kept=entries.Where(alive).Select(x=>x.Ip).ToList();
  for(int i=0;i<near.Count;i++){
   string city=near[i].Code+"|"+near[i].City;if(!cities.ContainsKey(city))cities[city]=new[]{cities.Count,0};
   cities[city][1]++;
   if(i<Math.Max(150,30*top) || known.Contains(near[i].Id) || known.Contains(near[i].Name) || (cities[city][0]<10+2*top && cities[city][1]<=Math.Max(4,2*perCity)))kept.Add(near[i].Ip);
  }
  return kept.Distinct().ToList();
 }
 static string Land(string code){return Countries.Name(code);}

 public sealed class LastInCity:Exception {public LastInCity(string text):base(text){}}
 public Ranking Rank(Route from,bool local){
  var r=from.Copy();Say("Reading the entry server and exit lists...");Status("lists");
  if(r.Rules.Split)r.Rules=r.Rules.Base();
  if(r.Cities.Count>0 && r.Include.Count==0)r.MaxPerCity=0;                // Otherwise one city would leave two servers to try.
  offline=false;ReadAhead(Api+"/relays",Api+"/exits2",MullvadApi);
  var entryList=Js.Rows(Catalog(Api+"/relays","relays"));var exitList=Catalog(Api+"/exits2","exits").Rows("exits");
  Say("Reading Mullvad server details and city coordinates...");
  var mullvad=Catalog(MullvadApi,"mullvad");var machines=mullvad.O("wireguard").Rows("relays");
  var hosts=new Dictionary<string,JsonObject>(StringComparer.OrdinalIgnoreCase);foreach(var m in machines)hosts[m.S("hostname")]=m;
  Net.KnownHosts(r.OnlyHosts.Concat(r.Hosts),machines);
  var got=new Dictionary<string,List<int>>();var entries=new List<Server>();
  foreach(var x in entryList){
   string ip=x.S("ip_v4");if(!r.Rules.Allows(x) || !Net.Public(ip))continue;
   got[ip]=new List<int>();entries.Add(new Server{Id=x.S("id"),City=x.S("city_name"),Code=x.S("country_code").ToUpperInvariant(),Place=PlaceIn(mullvad,x.S("country_code"),x.S("city_code")),Ip=ip});
  }
  string hereId="",hereCity="",hereCode="",hereName="";
  if(r.SameCity){
   // The list has the city code. The connection's own copy is only used if the server has just left the list.
   var here=exitList.FirstOrDefault(x=>x.S("id")==r.CityNow.ExitId);
   hereId=r.CityNow.ExitId;hereCity=here==null?r.CityNow.ExitCityCode:here.S("city_code");hereCode=here==null?r.CityNow.ExitCountry:here.S("country_code");hereName=here==null?r.CityNow.ExitCity:here.S("city_name");
  }
  var names=new Dictionary<string,string>();                    // Of the chosen cities
  int skipped=0,filtered=0;r.Blocked=0;var never=Never();var exits=new List<Server>();
  foreach(var x in exitList){
   string code=x.S("country_code").ToUpperInvariant();
   if(r.InheritedCountry!="" && code!=r.InheritedCountry.ToUpperInvariant())continue;
   if(r.SameCity && (x.S("id")==hereId || !code.Equals(hereCode,StringComparison.OrdinalIgnoreCase) || x.S("city_code")!=hereCity))continue;
   if(r.Chosen){if(!r.Takes(code,x.S("city_code")))continue;if(r.Cities.Contains(Route.City(code,x.S("city_code"))))names[Route.City(code,x.S("city_code"))]=x.S("city_name");}
   else if(r.BothHops!=""){if(!Regex.IsMatch(code,"^[A-Z]{2}$"))continue;}
   else if(!r.SameCity && (code==r.HomeCode.ToUpperInvariant())!=local)continue;
   if(r.Exclude.Contains(code))continue;
   // Some allowed entry server has to be left in another country.
   if(r.Separate && (!Regex.IsMatch(code,"^[A-Z]{2}$") || entries.All(n=>n.Code==code)))continue;
   JsonObject m;hosts.TryGetValue(x.S("provider_id"),out m);string ip=m.S("ipv4_addr_in"),company=m.S("provider");
   if(m==null || !m.Is("active") || !Net.Public(ip)){skipped++;continue;}
   if(never.Contains(x.S("id"))){if(x.S("id")!=hereId)r.Blocked++;filtered++;continue;}
   // An exit without a known company may be at the one to avoid.
   if((r.Owned && !m.Is("owned")) || (r.OnlyHosts.Count>0 && !r.OnlyHosts.Contains(company,StringComparer.OrdinalIgnoreCase)) || (r.Hosts.Count>0 && (company=="" || r.Hosts.Contains(company,StringComparer.OrdinalIgnoreCase)))){filtered++;continue;}
   if(!got.ContainsKey(ip))got[ip]=new List<int>();
   exits.Add(new Server{Id=x.S("id"),Name=x.S("provider_id"),City=x.S("city_name"),Code=code,Place=PlaceIn(mullvad,x.S("country_code"),x.S("city_code")),Ip=ip,Owned=m.Is("owned"),Ram=m.Is("stboot"),Host=company});
  }
  if(entries.Count==0 && r.Rules.Entry!="")throw new Exception("Entry server "+r.Rules.Entry+" is not available, or your country rules do not allow it. Choose another.");
  if(entries.Count==0)throw new Exception("Obscura returned no usable entry servers.");
  string side=local?"in":"outside",place=Land(r.HomeCode);
  if(r.BothHops!=""){side="in";place="any country";}
  if(r.Chosen){side="in";place=string.Join(", ",r.Include.OrderBy(c=>c,StringComparer.Ordinal).Select(Land).Concat(r.Cities.Select(c=>names.ContainsKey(c)?names[c]:c)));}
  if(r.Exclude.Count>0)place+=" (not "+string.Join(", ",r.Exclude.OrderBy(c=>c,StringComparer.Ordinal))+")";
  if(exits.Count==0){
   Func<string,string> tidy=t=>t.Replace("  "," ").Trim();string limits=filtered>0?Limits(r):"";
   if(r.SameCity)throw new LastInCity(tidy("No other server in "+hereName+" fits your choices. "+Limits(r)+" Use Change exit to leave the city."));
   // Every other country was left out above, so the reasons below would be wrong.
   if(r.InheritedCountry!="")throw new Exception(tidy("Strict mode keeps your exit in "+Land(r.InheritedCountry)+", and no exit there fits this choice. "+limits+" To change country, connect with a profile or My settings."));
   if(r.Chosen)throw new Exception(tidy("Obscura has no Mullvad exits in "+place+" that match. "+limits));
   if(local && filtered==0)throw new Exception("Obscura has no Mullvad exits in "+Land(r.HomeCode)+". Choose 'Fastest exits outside "+Land(r.HomeCode)+"' instead.");
   throw new Exception(tidy("No exits "+side+" "+place+" match. "+filtered+" removed by filters. "+Limits(r)));
  }
  if(r.NewExit || r.SameCity){var now=TryState();exits=NewExits(exits,now==null?"":now.Server,RouteSamples(),P.Unix,r.SameCity);}
  JsonObject learned=null;var hours=new Dictionary<string,HourScore>();
  if(r.Learned || r.Privacy){
   learned=Js.Object(Files.TryRead(InData("sessions.json"))).O("servers");
   if(User.Text("HourRanking")!="0")hours=Ledger.Scores(User.Rows("ExitHours"),P.Now);
  }
  Server entry=null;List<Ranked> ordered;int answered=0,pinged=exits.Count;
  if(r.Privacy){
   Say("Privacy Mode: no direct pings. Recent tunnel history first, then nearest to your region.");
   // Distance from the middle of the home country's cities. Nothing is sent to work it out.
   var cities=mullvad.O("locations")==null || r.HomeCode==""?new List<JsonNode>():mullvad.O("locations").Where(x=>x.Key.StartsWith(r.HomeCode.ToLowerInvariant()+"-")).Select(x=>x.Value).ToList();
   double lat=cities.Count==0?0:cities.Average(c=>c.N("latitude")??0),lon=cities.Count==0?0:cities.Average(c=>c.N("longitude")??0);
   ordered=exits.Select(x=>new Ranked{Exit=x,Km=cities.Count>0 && x.Place!=null?Math.Round(Net.Km(lat,lon,x.Place[0],x.Place[1])):double.PositiveInfinity}).OrderBy(x=>x.Km).ThenBy(x=>x.Exit.Name,StringComparer.OrdinalIgnoreCase).ToList();
  }else{
   var addresses=got.Keys.ToList();var source=P.Physical();
   if(source!=null)Say("Pinging from "+source.Name+" ("+source.Ip+"), outside any VPN tunnel.");
   else Warn("No physical adapter with a default route found. Pings use the normal route, which may be a VPN tunnel.");
   Say(entries.Count+" entry servers, "+exits.Count+" exits ("+skipped+" inactive, "+filtered+" filtered out). Pinging "+addresses.Count+" addresses.");
   Status("ping",("round",0),("of",r.Samples),("count",addresses.Count));
   int needed=(int)Math.Ceiling(.8*r.Samples);var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   if(r.Learned){if(learned!=null)foreach(var x in learned)known.Add(x.Key);foreach(var x in hours.Keys)known.Add(x);}
   for(int round=1;round<=r.Samples;round++){
    CheckCancel();Say("Ping round "+round+" of "+r.Samples);
    var rtt=P.Ping(source==null?null:source.Ip,addresses.ToArray(),r.TimeoutMs,64);
    for(int i=0;i<addresses.Count;i++)if(rtt[i]>=0)got[addresses[i]].Add(rtt[i]);
    if(StatusFile!=""){
     var low=exits.Where(x=>got[x.Ip].Count>0).OrderBy(x=>got[x.Ip].Min()).FirstOrDefault();
     if(low!=null)Status("ping",("round",round),("of",r.Samples),("count",addresses.Count),("ms",got[low.Ip].Min()),("server",low.Name),("city",low.City));
     else Status("ping",("round",round),("of",r.Samples),("count",addresses.Count));
    }
    if(round==2 && r.Samples>2){
     addresses=PingTargets(entries,exits,got,needed-r.Samples+2,known,r.Top,r.MaxPerCity);pinged=exits.Count(x=>addresses.Contains(x.Ip));if(addresses.Count==0)break;
    }
   }
   foreach(var x in entries.Concat(exits)){x.Replies=got[x.Ip].Count;if(x.Replies>=needed)x.Ping=Net.Median(got[x.Ip].Select(v=>(double)v));}
   // Obscura races every entry server and keeps the fastest handshake: use its own last race when recent.
   var alive=entries.Where(x=>x.Ping!=null).OrderBy(x=>x.Ping).ThenBy(x=>x.Id,StringComparer.OrdinalIgnoreCase).ToList();
   if(alive.Count==0)throw new Exception("No entry server answered reliably. ICMP may be blocked on this connection.");
   entry=alive[0];string basis="fastest ping";var race=Race.Last(P.LogFile,P.Now.AddMinutes(-30));
   if(race!=null && race.Chosen!=""){var seen=alive.FirstOrDefault(x=>x.Id==race.Chosen);if(seen!=null){entry=seen;basis="Obscura's last relay race at "+race.Time.ToString("HH:mm");}}
   if(entry.Place==null)throw new Exception("No coordinates for the entry server city "+entry.City+".");
   Say("");Say("Entry servers. Obscura picks the fastest itself.","head");
   foreach(var x in alive.Take(4))Say("  "+x.Id.PadRight(10)+x.City.PadRight(18)+x.Ping+" ms   "+x.Replies+"/"+r.Samples);
   Say("Expected entry server: "+entry.Id+", from "+basis+".");
   // Entry to exit cannot be measured from outside the tunnel. Estimate two ways and keep the larger:
   // distance (1 ms + 0.015 ms per km), and your ping to the exit minus your ping to the entry server.
   ordered=new List<Ranked>();
   foreach(var x in exits){
    if(x.Ping==null || x.Place==null)continue;
    var via=entry;if(r.Separate && x.Code==entry.Code){via=alive.FirstOrDefault(a=>a.Place!=null && a.Code!=x.Code);if(via==null)continue;}
    double leg=Math.Max(1.0+.015*Net.Km(via.Place[0],via.Place[1],x.Place[0],x.Place[1]),x.Ping.Value-via.Ping.Value);
    ordered.Add(new Ranked{Exit=x,Leg=Math.Round(leg,0),Total=Math.Round(via.Ping.Value+leg,0),Via=via.Id});
   }
   if(ordered.Count==0)throw new Exception("No Mullvad exit answered reliably. ICMP may be blocked on this connection.");
   answered=ordered.Count;ordered=ordered.OrderBy(x=>x.Total).ThenBy(x=>x.Exit.Ping).ThenBy(x=>x.Exit.Name,StringComparer.OrdinalIgnoreCase).ToList();
  }
  if(r.Learned || r.Privacy)ordered=LearnedOrder(ordered,learned,P.Unix,hours).OrderBy(x=>x.Score).ThenBy(x=>x.Total??double.NegativeInfinity).ThenBy(x=>x.Km).ThenBy(x=>x.Exit.Name,StringComparer.OrdinalIgnoreCase).ToList();
  if(r.MaxPerCity>0){
   var per=new Dictionary<string,int>();
   ordered=ordered.Where(x=>{string k=x.Exit.Code+"|"+x.Exit.City;int n;per.TryGetValue(k,out n);per[k]=n+1;return n<r.MaxPerCity;}).ToList();
  }
  var best=ordered.Take(r.Top).ToList();string name=entry==null?"automatic":entry.Id;
  Status("ranked",("server",best[0].Exit.Name),("city",best[0].Exit.City),("country",best[0].Exit.Code),("ms",best[0].Total),("relay",name),("count",best.Count));
  if(r.Privacy){for(int i=0;i<best.Count;i++)Say("  "+(i+1)+"  "+best[i].Exit.Name.PadRight(20)+best[i].Exit.City+", "+Land(best[i].Exit.Code));}
  else{
   Say(P.Now.ToString("yyyy-MM-dd HH:mm:ss")+" | "+answered+" of "+pinged+" exits answered at least 80% of pings."+(pinged<exits.Count?" "+(exits.Count-pinged)+" others were too far away or did not answer.":""));
   Say("");Say("Top "+r.Top+" exits "+side+" "+place+"  |  via entry server "+entry.Id+" ("+entry.City+", "+entry.Ping+" ms)","head");
   for(int i=0;i<best.Count;i++){var b=best[i];Say("  "+(i+1)+"  "+(b.Total+" ms").PadRight(9)+b.Exit.Name.PadRight(20)+(b.Exit.City+", "+Land(b.Exit.Code)).PadRight(30)+b.Exit.Host+(b.Exit.Owned?", owned":"")+(b.Exit.Ram?", RAM":""));}
   if(best.Count<r.Top)Say("Only "+best.Count+" available.","warn");
   Say("The time is your ping to "+entry.Id+" plus the estimated way from there to the exit.");
  }
  if(ResultFile!=""){
   var rows=best.Select(b=>Js.Make(("id",b.Exit.Id),("server",b.Exit.Name),("city",b.Exit.City),("country",b.Exit.Code),("ms",b.Total),("direct",b.Exit.Ping),("host",b.Exit.Host),("owned",b.Exit.Owned),("ram",b.Exit.Ram)));
   try{Files.WriteWhole(ResultFile,Js.Text(Js.Make(("time",P.Unix),("relay",name),("exits",rows))));}catch(IOException e){Warn("Could not write the results: "+e.Message);}
  }
  return new Ranking{Best=best,Entry=entry};
 }

 // Ranks, then connects to what "pick" says: a number, or T to test them all first. Without one the terminal asks.
 public Func<List<Ranked>,string> AskPick;
 // Without a profile or Privacy Mode, home is where your own connection is. That can be another country than the one set in Windows.
 bool UseIpHome(Route r){
  string code=r.Privacy || r.HomeSet || r.ProfileName!="" || KillWanted().On?"":IpCountry();
  if(code!="")r.HomeCode=code;return code!="";
 }
 public void RankAndAct(Route from,bool local,string pick){
  var r=from.Copy();bool control=!r.RankOnly && P.MayControl();
  if(r.ProfileName!="" || r.BothHops!="" || !r.Strict)r.InheritedCountry="";
  if(r.Compare)pick="T";
  if(!r.RankOnly && pick!="" && !r.SameCity && !control){StartService();control=P.MayControl();}
  else if(control && pick!="" && !r.SameCity)StartService();
  if(r.SameCity){
   var before=State();if(!before.On)throw new Exception("Connect first. Then Hopscura can move to another server in the same city.");
   r.CityNow=before;
   // Without a profile, the companies this connection had to avoid still count, and so does allowing only Mullvad's own servers.
   if(r.ProfileName==""){
    var made=User.Object("ActiveProfile");
    if(made!=null && made.S("exit")==before.ExitId){if(r.Hosts.Count==0)r.Hosts=Net.Hosts(made.S("hosts"));if(made.Is("owned"))r.Owned=true;r.Picked=made.Is("chosen");}
   }
   // Servers in one city are equally far away, so pings would only cost time.
   pick="1";r.Privacy=true;r.MaxPerCity=0;
  }
  if(!r.Privacy && KillWanted().On){r.Privacy=true;Say("The kill switch blocks direct pings, so exits are ranked without them.");}
  if(r.BothHops!=""){r=UseBothHops(r);local=false;}
  else if(UseIpHome(r))Say("Ranking using physical IP region "+r.HomeCode+".");
  var best=Rank(r,local).Best;
  if(!control){Say(P.ObscuraInstalled()?"Hopscura cannot control Obscura, so it only ranks.":"Install Obscura VPN to connect to these exits.","warn");return;}
  bool asked=pick=="";if(asked && AskPick!=null){pick=AskPick(best);if(pick!="")StartService();}
  pick=pick.ToUpperInvariant();rulesReady=false;int n;
  // "1" is whichever is fastest, so the next may take its place. Any other number is an exit the person chose.
  if(int.TryParse(pick,out n) && n>=1 && n<=best.Count)ConnectExit(r,best[n-1],asked || n>1?null:best.Skip(n).ToList());
  else if(pick=="T")TestExits(r,best);
  else if(pick!="")throw new Exception("There is no exit "+pick+" in this ranking. It has "+best.Count+(best.Count==1?" exit.":" exits."));
 }
}
}
