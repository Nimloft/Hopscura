using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Hopscura {
static partial class Tests {
 static JsonObject J(string text){return Js.Object(text);}
 static ObscuraState St(string entry,string entryCountry,string exit,string exitCountry,string state="connected"){return new ObscuraState{State=state,EntryId=entry,EntryCountry=entryCountry,ExitId=exit,Server=exit,ExitCountry=exitCountry,Transport="quic"};}

 // ---- Rules
 static void TestRules(){
  var list=new List<JsonObject>{FakePlatform.S("ams","nl","8.8.8.8"),FakePlatform.S("lon","gb","1.1.1.1")};
  Same("1.1.1.1",string.Join(",",Rules.Make("NL","").Blocks(list)),"Allow list");Same("1.1.1.1",string.Join(",",Rules.Make("","UK").Blocks(list)),"Block list");
  Refused(()=>Rules.Make("GB","UK"),"allowed and avoided");Refused(()=>Rules.Make("1.1.1.1",""),"an address");Refused(()=>Rules.Make("DE","").Blocks(list),"nothing left");
  Refused(()=>Rules.Make("NL","").Blocks(list.Append(FakePlatform.S("x","gb","127.0.0.1"))),"a private address");Refused(()=>Rules.Make("NL","").Blocks(list.Append(FakePlatform.S("x","gb","8.8.8.8"))),"a list that contradicts itself");
  Refused(()=>Rules.Make("ZZ",""),"a country that does not exist");
  Same("Match",Rules.Make("NL","").Verdict(St("ams","nl","exit1","ch"),"exit1"),"Route");Same("Exit mismatch",Rules.Make("NL","").Verdict(St("ams","nl","exit1","ch"),"other"),"Exit");Same("Entry mismatch",Rules.Make("NL","").Verdict(St("lon","gb","exit1","ch"),"exit1"),"Entry");
  Same("No target",new Rules().Verdict(St("ams","nl","x","ch"),""),"Without a target");Same("Incomplete",new Rules().Verdict(new ObscuraState{EntryCountry="nl",ExitCountry="ch"},"x"),"Without data");
  // One entry server
  var pin=Rules.Make("","","ams-001");Same("1.0.0.1,1.1.1.1,8.8.4.4",string.Join(",",pin.Blocks(FakePlatform.Entries).OrderBy(x=>x)),"Every other server is blocked, also in the same country");
  Must(Refused(()=>Rules.Make("","","PAR-009").Blocks(FakePlatform.Entries),"a server that is gone").Contains("PAR-009 is not available"),"Unclear message");
  foreach(var bad in new[]{"AMS-001'","a b","-x","x","AMS-001\n",new string('a',40)})Refused(()=>Rules.Make("","",bad),"entry server "+bad);
  var kept=Rules.For(Rules.For(Rules.Make("","US","AMS-001"),"de",true,true).Base(),"fr",true,true);Same("AMS-001 US,FR",kept.Entry+" "+kept.Exclude,"The choice when the exit country changes");
  Same("Entry mismatch",pin.Verdict(St("AMS-002","nl","x1","de"),"x1"),"Another server in the same city");
  Refused(()=>Rules.For(Rules.Make("NL",""),"nl",true,false),"no entry server left outside the exit country");
  var strict=Rules.Of(Rules.For(Rules.Make("",""),"nl",true,true).Json());Same("Exit country mismatch",strict.Violation(St("a","be","x","de")),"Strict");Same("Entry mismatch",strict.Violation(St("a","nl","x","nl")),"Kept apart");Same("",strict.Violation(St("a","be","x","nl")),"A good route");
  // A new entry server: never one that was skipped, and it starts over once all have been.
  var none=new Rules();var next=none.WithNewEntry("AMS-001",FakePlatform.Entries.ToList());Same("AMS-001",next.Skip,"Skipped");Must(!next.Allows(FakePlatform.Entries[0]) && next.Allows(FakePlatform.Entries[1]),"Skips the wrong one");
  next.Skip="AMS-001,AMS-002,LON-001";Same("LON-002",next.WithNewEntry("LON-002",FakePlatform.Entries.ToList()).Skip,"Starts over");Refused(()=>pin.WithNewEntry("AMS-001",FakePlatform.Entries.ToList()),"a new one while one is chosen");
  // Addresses that are never pinged
  foreach(var ip in new[]{"10.0.0.1","127.0.0.1","192.168.1.1","172.16.0.1","172.31.9.9","100.64.0.1","169.254.1.1","0.0.0.0","224.0.0.1","255.255.255.255","192.0.2.1","198.51.100.7","203.0.113.9","198.18.0.1","192.88.99.1","1.2.3","1.2.3.4.5","01.2.3.4","256.1.1.1","::1","","a"})Must(!Net.Public(ip),"Public: "+ip);
  foreach(var ip in new[]{"8.8.8.8","172.32.0.1","100.128.0.1","193.32.126.240"})Must(Net.Public(ip),"Not public: "+ip);
  foreach(var x in "138.199.24.0:DataPacket 138.199.25.255:DataPacket 138.199.26.0: 138.199.23.255: 89.187.187.255:DataPacket 212.50.235.1:IT7_Networks 8.8.8.8: nonsense: :".Split(' '))Same(x.Split(':')[1].Replace("_"," "),Net.EntryHost(x.Split(':')[0]),"Company of "+x);
  foreach(var bad in new[]{"a'b","-x","a;$(x)",new string('a',41)})Refused(()=>Net.Hosts(bad),"company "+bad);Same("DataPacket",string.Join(",",Net.Hosts(" Datacamp ,cdn77,datapacket")),"One company with several names");
 }

 // ---- Ranking on made-up lists
 static string Lists(FakePlatform p,JsonObject[] entries,JsonObject[] exits,JsonObject mullvad){p.Pages[Engine.Api+"/relays"]=Js.Text(Js.Of(entries));p.Pages[Engine.Api+"/exits2"]=Js.Text(Js.Make(("exits",exits)));p.Pages[Engine.MullvadApi]=Js.Text(mullvad);return "";}
 static JsonObject X(string id,string country,string city){return Js.Make(("id",id),("country_code",country),("city_code",city),("city_name",city),("provider_id",id));}
 static JsonObject M(string name,string ip="9.9.9.9",string company="",bool owned=false,bool active=true){var o=Js.Make(("hostname",name),("active",active),("ipv4_addr_in",ip),("owned",owned));if(company!="")o["provider"]=company;return o;}
 static JsonObject Mull(JsonObject[] servers,params (string,double,double)[] cities){var l=new JsonObject();foreach(var c in cities)l[c.Item1]=Js.Make(("latitude",c.Item2),("longitude",c.Item3));return Js.Make(("locations",l),("wireguard",Js.Make(("relays",servers))));}
 static string Names(Engine e,Route r,bool local=false){return string.Join(",",e.Rank(r,local).Best.Select(x=>x.Exit.Name));}
 static void TestRanking(){
  var p=new FakePlatform();var e=Make(p);
  Lists(p,FakePlatform.Entries,new[]{X("al-tia","al","tia"),X("ie-dub","ie","dub"),X("au-syd","au","syd")},Mull(new[]{M("al-tia"),M("ie-dub"),M("au-syd")},("gb-lon",51.5,-0.1),("gb-mnc",53.5,-2.2),("al-tia",41.3,19.8),("ie-dub",53.3,-6.3),("au-syd",-33.9,151.2)));
  Func<Route> priv=()=>new Route{HomeCode="GB",Privacy=true};Same("ie-dub,al-tia,au-syd",Names(e,priv()),"Without history the nearest come first");
  File.WriteAllText(Path.Combine(e.Data,"sessions.json"),"{\"servers\":{\"au-syd\":{\"count\":5,\"last\":"+p.Unix+",\"avg\":21},\"ie-dub\":{\"count\":9,\"last\":"+p.Unix+",\"avg\":5,\"until\":"+(p.Unix+60000)+"}}}");
  Same("au-syd,al-tia",Names(e,priv()),"History first, and a slow one rests");File.Delete(Path.Combine(e.Data,"sessions.json"));
  // Hosting companies and servers Mullvad owns
  Lists(p,FakePlatform.Entries,new[]{X("nl-a","nl","ams"),X("nl-b","nl","ams"),X("nl-c","nl","ams"),X("nl-d","nl","ams")},Mull(new[]{M("nl-a","9.9.9.9","DataPacket",true),M("nl-b","8.8.4.4","M247"),M("nl-c","8.8.8.8"),M("nl-d","1.1.1.1","31173",true)}));
  Func<Action<Route>,Route> with=x=>{var r=priv();r.MaxPerCity=0;x(r);return r;};
  Same("nl-a,nl-b,nl-c,nl-d",Names(e,with(r=>{})),"No limits");foreach(var n in new[]{"DataPacket","datapacket"," Datacamp ","CDN77"})Same("nl-b,nl-d",Names(e,with(r=>r.Hosts=Net.Hosts(n))),"Avoiding "+n);
  Same("nl-a,nl-d",Names(e,with(r=>r.Owned=true)),"Owned");Same("nl-d",Names(e,with(r=>{r.Owned=true;r.Hosts=Net.Hosts("DataPacket");})),"Owned, and not at a company to avoid");Same("nl-a,nl-b",Names(e,with(r=>r.OnlyHosts=Net.Hosts("m247,datacamp"))),"Only these companies");
  Refused(()=>e.Rank(with(r=>r.Hosts=Net.Hosts("DataPaket")),false),"a misspelt company");Same("nl-a,nl-b,nl-d",Names(e,with(r=>r.Hosts=Net.Hosts("Creanova"))),"A company without exits here");
  string why=Refused(()=>e.Rank(with(r=>{r.Include=new List<string>{"NL"};r.Hosts=Net.Hosts("DataPacket,M247,31173");}),false),"nothing left");Must(Regex.IsMatch(why,"Netherlands.*avoid.*DataPacket"),"Unclear: "+why);
  why=Refused(()=>e.Rank(with(r=>{r.InheritedCountry="DE";r.Include=new List<string>{"NL"};}),false),"strict mode elsewhere");Same("Strict mode keeps your exit in Germany, and no exit there fits this choice. To change country, connect with a profile or My settings.",why,"Message");
  Same(2,e.Rank(priv(),false).Best.Count,"At most two in a city");
  // One exit chosen directly keeps to the same limits.
  Action<string,Route> pick=(id,r)=>e.ConnectById(r,id);p.Mode="none";
  Refused(()=>pick("nl-a",with(r=>r.Hosts=Net.Hosts("DataPacket"))),"an exit at a company to avoid");Refused(()=>pick("nl-c",with(r=>r.Hosts=Net.Hosts("DataPacket"))),"an exit at an unknown company");Refused(()=>pick("nl-b",with(r=>r.Owned=true)),"a rented exit");
  Refused(()=>pick("nl-a",with(r=>r.InheritedCountry="DE")),"an exit outside the strict country");Refused(()=>pick("nl-a",with(r=>{r.Where="Local";})),"an exit outside the route");Refused(()=>pick("nl-a' ;x",priv()),"not an id");Must(!p.Sent.Contains("setTunnelArgs"),"A refused exit reached Obscura");
  // Both servers outside a country
  Lists(p,FakePlatform.Entries,new[]{X("gb-test","gb","lon"),X("nl-test","nl","ams")},Mull(new[]{M("gb-test"),M("nl-test","8.8.4.4")}));
  Func<string,string,Route> both=(how,avoid)=>e.UseBothHops(new Route{HomeCode="GB",Privacy=true,BothHops=how,Avoid=avoid});
  Same("nl-test",Names(e,both("Abroad","US")),"Abroad");Same("gb-test",Names(e,both("Exclude","NL")),"Home may be used when only others are avoided");Refused(()=>both("Exclude",""),"nothing to avoid");
  Refused(()=>e.UseBothHops(new Route{BothHops="Abroad"}),"no home country");Refused(()=>e.UseBothHops(new Route{BothHops="Abroad",HomeCode="US",HomeGuessed=true}),"a guessed home country");Refused(()=>e.Rank(both("Abroad","NL"),false),"nothing left");
  // With pings: the total goes over the entry server, and the ones that are too far away are pinged twice only.
  var many=Enumerable.Range(0,400).Select(i=>X("se-"+i.ToString("000"),"se","c"+i/4)).ToArray();
  Lists(p,FakePlatform.Entries.Select(x=>{x=(JsonObject)x.DeepClone();return x;}).ToArray(),many,Mull(Enumerable.Range(0,400).Select(i=>M("se-"+i.ToString("000"),"45.0."+i/250+"."+(i%250+1))).ToArray(),new[]{("nl-amsterdam",52.3,4.9),("gb-london",51.5,-0.1)}.Concat(Enumerable.Range(0,100).Select(i=>("se-c"+i,59.0+i*.01,18.0))).ToArray()));
  var counts=new List<int>();p.Card=new Adapter{Ip="192.168.1.9",Name="Ethernet"};
  p.Pinged=t=>{counts.Add(t.Length);return t.Select(ip=>ip=="8.8.8.8"?10:ip=="8.8.4.4"?12:ip.StartsWith("45.")?20+int.Parse(ip.Split('.')[2])*250+int.Parse(ip.Split('.')[3]):15).ToArray();};
  var best=e.Rank(new Route{HomeCode="GB"},false);Same("se-000",best.Best[0].Exit.Name,"Nearest");Same("AMS-001",best.Entry.Id,"Entry");Must(counts.Count==5 && counts[0]==404 && counts[2]<=160 && counts[4]==counts[2],"Pings per round: "+string.Join(",",counts));Must(best.Best[0].Total>=21,"Total "+best.Best[0].Total);
  p.Pinged=t=>t.Select(x=>-1).ToArray();Refused(()=>e.Rank(new Route{HomeCode="GB"},false),"no answers at all");
  // New exits
  var four="abcd".Select(c=>new Server{Name=c.ToString()}).ToList();long now=p.Unix;Func<string,string,int,string> fresh=(cur,used,n)=>string.Join("",Engine.NewExits(four.Take(n).ToList(),cur,used.Split(' ').Where(x=>x!="").Select(x=>Js.Make(("exit",x.Substring(0,1)),("time",now-60000L*int.Parse(x.Substring(1))))),now,false).Select(x=>x.Name));
  Same("cd",fresh("a","b5 c45",4),"Recent ones are left out");Same("b",fresh("a","b5",2),"Better a recent one than the current one");Same("a",fresh("a","",1),"The only one");Same("dcb",fresh("a","b5 c6 d7 b15",4),"All used: longest ago first");
  Same("d",string.Join("",Engine.NewExits(four,"a",new[]{Js.Make(("exit","b"),("time",now-300000)),Js.Make(("exit","c"),("time",now-360000)),Js.Make(("exit","d"),("time",now-420000))},now,true).Select(x=>x.Name)),"In one city: the one used longest ago");
 }
 // Maximum privacy, from the saved profile to the rules of the connection.
 static void TestProfiles(){
  var p=new FakePlatform();var e=Make(p);e.Profiles.Set("Max",Engine.PrivateProfile("PL"));
  Lists(p,new[]{FakePlatform.S("ZRH-001","ch","1.1.1.1"),FakePlatform.S("PRG-001","cz","8.8.8.8"),FakePlatform.S("AMS-001","nl","9.9.9.9")},"ch-good ch-rent fi-good fi-same pl-home se-eyes".Split(' ').Select(n=>X(n,n.Substring(0,2),"x")).ToArray(),
   Mull(new[]{M("ch-good","8.8.4.4","31173",true),M("ch-rent","8.8.4.4","M247"),M("fi-good","8.8.4.4","Blix",true),M("fi-same","8.8.4.4","DataPacket",true),M("pl-home","8.8.4.4","xtom",true),M("se-eyes","8.8.4.4","31173",true)}));
  var r=e.UseProfile("max",new Route{HomeCode="PL"});Must(r.Strict && r.Separate && r.Privacy && r.BothHops=="" && r.Pick=="1" && r.Dns.S("provider")=="obscura" && r.Owned,"Maximum privacy lost an option");
  Same("ch-good,fi-good",string.Join(",",e.Rank(r,false).Best.Select(x=>x.Exit.Name).OrderBy(x=>x)),"Its exits");
  foreach(var c in new[]{("ch","PRG-001"),("fi","ZRH-001,PRG-001")}){var rules=Rules.For(r.Rules.Base(),c.Item1,true,true);Same(c.Item2,string.Join(",",Js.Rows(e.ReadJson(Engine.Api+"/relays")).Where(rules.Allows).Select(x=>x.S("id"))),"Entry servers for an exit in "+c.Item1);}
  // Names, also from before a rename
  e.Profiles.Set("Pinned","{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"US\",\"relay\":{\"only\":\"\",\"exclude\":\"US\",\"id\":\"AMS-001\"},\"privacy\":true,\"test\":false,\"hosts\":\"DataPacket,xtom\"}");e.Profiles.Set("Plain","{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false}");
  e.Profiles.Set("Bad","{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\",\"id\":\"a;b\"},\"privacy\":true,\"test\":false}");e.User.Set("Renamed","[{\"from\":\"Before\",\"to\":\"Pinned\"},{\"from\":\"Plain\",\"to\":\"Pinned\"},{\"from\":\"Lost\",\"to\":\"Nowhere\"},{\"from\":\"Odd\",\"to\":\"..\\\\x\"}]");
  var home=new Route{HomeCode="GB"};r=e.UseProfile("Pinned",home);Must(r.Rules.Entry=="AMS-001" && !r.ClearRules && r.Hosts.Count==2,"The profile lost something");Must(e.UseBothHops(r).Rules.Exclude.Contains("GB") && e.UseBothHops(r).Rules.Entry=="AMS-001","Both hops lost its entry server");
  r=e.UseProfile("Plain",r);Must(r.ClearRules && r.Rules.Entry=="" && r.Hosts.Count==0,"The last profile leaked into this one");Same("Pinned",e.UseProfile("before",home).ProfileName,"An old name");
  foreach(var n in new[]{"Lost","Odd","Never"})Same("Unknown profile: "+n,Refused(()=>e.UseProfile(n,home),n),"Message");Refused(()=>e.UseProfile("Bad",home),"a broken entry server");Refused(()=>e.UseProfile("../x",home),"a path");
  e.Profiles.Set("Net","{\"where\":\"Local\",\"countries\":\"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false,\"dns\":{\"provider\":\"network\"}}");Refused(()=>e.UseProfile("Net",home),"DNS outside the VPN in a profile");
  // Another server in the same city
  Lists(p,FakePlatform.Entries,new[]{X("x-ams-1","nl","ams"),X("x-ams-2","nl","ams"),X("x-rtm-1","nl","rtm"),X("x-ber-1","de","ber")},Mull(new[]{M("x-ams-1"),M("x-ams-2"),M("x-rtm-1"),M("x-ber-1")}));
  foreach(var land in new[]{"GB","NL"}){string to="";var q=new FakePlatform{Exit=X("x-ams-1","nl","ams")};foreach(var pg in p.Pages)q.Pages[pg.Key]=pg.Value;var f=Make(q);try{f.RankAndAct(new Route{HomeCode=land,SameCity=true},false,"T");}catch(Exception){}to=q.Wanted.FirstOrDefault()??"";Same("x-ams-2",to,"Same city with home "+land);}
  var one=new FakePlatform{Exit=X("x-rtm-1","nl","rtm")};foreach(var pg in p.Pages)one.Pages[pg.Key]=pg.Value;Must(Refused(()=>Make(one).RankAndAct(new Route{HomeCode="GB",SameCity=true},false,"1"),"a city with one server").StartsWith("No other server in"),"Unclear message");Must(!one.Sent.Contains("setTunnelArgs"),"Left the city");
 }

 // ---- Automation
 sealed class Auto {
  public FakePlatform P=new FakePlatform();public Engine E;public Automation A;public List<JsonObject> Sent=new List<JsonObject>();public bool Accept=true;public DateTime T;
  public Auto(){E=Make(P);T=P.Now;New();}
  public void New(){A=new Automation(E){Send=j=>{if(!Accept)return false;Sent.Add(j);return true;}};}
  public void Clear(){Sent.Clear();New();}
  public void End(string stage){File.WriteAllText(Path.Combine(E.Data,"status.json"),"{\"stage\":\""+stage+"\",\"time\":"+P.Unix+"}");}
 }
 static readonly ObscuraState OnX=new ObscuraState{State="connected",ExitId="x1",Server="x1"},Off1=new ObscuraState{State="disconnected"},Trying=new ObscuraState{State="connecting"};
 static void TestGuard(){
  var a=new Auto();var t=a.T;Action<string,ObscuraState,DateTime,string,string> go=(n,s,at,svc,bind)=>a.A.Guard(n,s,svc,at,bind);
  go("Cafe",Off1,t,"","");Same(0,a.Sent.Count,"Acted while turned off");a.E.User.Set("NetworkGuard","1");a.E.User.Set("TrustedNetworks","[\"Home\"]");go("Home",Off1,t,"","");Same(0,a.Sent.Count,"Acted on a trusted network");
  a.Accept=false;go("Cafe",Off1,t,"","");a.Accept=true;go("Cafe",Off1,t,"","");go("Cafe",Off1,t,"","");Must(a.Sent.Count==1 && a.Sent[0].S("action")=="connect" && a.Sent[0].Is("privacyMode"),"Must connect once, and try again when another job was running");
  go("home",Off1,t,"","");Same(2,a.Sent.Count,"Names must match exactly");a.E.User.Set("LastProfile","\"Travel\"");go("Hotel",Off1,t,"","");Must(a.Sent.Count==3 && a.Sent[2].S("profile")=="","Used a profile that no longer exists");
  a.Clear();go("Airport",OnX,t,"","");go("Airport",Off1,t,"","");Same(0,a.Sent.Count,"Undid a manual disconnect");
  foreach(var bind in new[]{"","Work"}){
   a.Clear();a.P.Seconds+=10;var at=t;go("Hotel",Off1,at,"",bind);a.End("error");int first=bind==""?1:0;go("Hotel",Off1,at.AddSeconds(50),"",bind);Same(first,a.Sent.Count,"Tried again too soon");
   foreach(int m in new[]{1,2,5,10}){at=at.AddMinutes(m);go("Hotel",Off1,at,"",bind);a.End("error");}
   Must(a.Sent.Count==first+4 && a.A.Note.StartsWith("Trying again") && a.Sent.All(x=>x.S("profile")==bind),"Tries after failing: "+a.Sent.Count+" "+a.A.Note);
   for(int i=0;i<3;i++){at=at.AddMinutes(20);go("Hotel",Off1,at,"",bind);}Must(a.Sent.Count==first+4 && a.A.Note.Contains("not protected"),"Must stop after five, and say so");
   foreach(var stage in new[]{"cancelled","disconnected","connected"}){a.Clear();a.P.Seconds+=10;go("Hotel",Off1,t,"",bind);a.End(stage);go("Hotel",Off1,t.AddHours(1),"",bind);Same(first,a.Sent.Count,"Connected again after: "+stage);}
  }
  a.Clear();a.P.Seconds+=10;go("Hotel",Off1,t,"","");a.End("error");go("Hotel",Trying,t.AddMinutes(1),"","");go("Hotel",Off1,t.AddHours(1),"","");Same(1,a.Sent.Count,"Connected again after Obscura was stopped while it tried by itself");
  a.Clear();go("Hotel",null,t,"stopped","");Same(1,a.Sent.Count,"Did not connect while the service was stopped");a.Clear();go("Hotel",null,t,"","");go("Hotel",null,t,"","");Same("",a.A.Note,"Warned at once");go("Hotel",null,t,"","");Must(a.Sent.Count==0 && a.A.Note.Contains("does not answer"),"Said nothing while Obscura does not answer");
 }
 static void TestPrograms(){
  var a=new Auto();var t=a.T;string exe=Os.Win?".exe":"";var u=a.E.User;u.Set("AppProfiles","[{\"app\":\"../evil"+exe+"\",\"profile\":\"Game\",\"auto\":true},{\"app\":\"game"+exe+"\",\"profile\":\"Game\",\"auto\":true},{\"app\":\"work"+exe+"\",\"profile\":\"Work\",\"auto\":false}]");
  a.E.Profiles.Set("Travel","{}");u.Set("LastProfile","Travel");Action<ObscuraState,double,double> go=(s,bits,sec)=>a.A.Programs(s,bits,t.AddSeconds(sec));
  go(OnX,0,0);Must(!a.A.Waiting,"Rule matched with nothing running");a.P.Running=new List<string>{"game"};for(int i=1;i<5;i++)go(OnX,100,5+i);go(OnX,5e6,10);Same(0,a.Sent.Count,"Switched during a download");
  for(int i=1;i<6;i++)go(OnX,100,11+i);Must(a.Sent.Count==1 && a.Sent[0].S("profile")=="Game","Did not switch when quiet");u.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Game\"}");a.P.Running.Clear();for(int i=1;i<8;i++)go(OnX,0,30+i);Must(a.Sent.Count==2 && a.Sent[1].S("profile")=="Travel","Did not switch back");
  // Ask first
  a.P.Running=new List<string>{"work"};go(OnX,0,60);Must(a.A.Offer.S("profile")=="Work" && a.Sent.Count==2,"Must ask first");u.Set("AppAnswer","wrong yes");go(OnX,0,61);Same(2,a.Sent.Count,"Accepted an answer to another question");u.Set("AppAnswer",a.A.Offer.S("id")+" yes");go(OnX,0,62);Must(a.Sent.Count==3 && a.A.Offer==null,"Answer ignored");
  a.P.Running.Clear();go(OnX,0,70);Must(!a.A.Waiting,"Offered to undo a switch that never became active");a.P.Running=new List<string>{"game"};go(Off1,0,80);Must(!a.A.Waiting,"Connected a VPN that was off");
  a.New();u.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"\"}");go(OnX,9e6,0);go(OnX,9e6,125);Must(!a.A.Waiting && a.A.Note.Contains("busy") && a.Sent.Count==3,"Kept waiting on a busy connection");
  // The profile to go back to gets another name while the program is open, and then another profile takes the old one.
  a=new Auto();u=a.E.User;u.Set("AppProfiles","[{\"app\":\"game"+exe+"\",\"profile\":\"Game\",\"auto\":true}]");a.E.Profiles.Set("Travel","{}");a.E.Profiles.Set("Game","{}");u.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Travel\"}");a.P.Running=new List<string>{"game"};for(int i=1;i<7;i++)a.A.Programs(OnX,0,t.AddSeconds(i));
  u.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Game\"}");a.E.Profiles.Delete("Travel");a.E.Profiles.Set("Trip","{}");u.Set("Renamed","[{\"from\":\"Travel\",\"to\":\"Trip\"}]");a.A.Programs(OnX,0,t.AddSeconds(10));a.E.Profiles.Set("Travel","{}");a.P.Running.Clear();for(int i=1;i<8;i++)a.A.Programs(OnX,0,t.AddSeconds(20+i));
  Same("Game,Trip",string.Join(",",a.Sent.Select(x=>x.S("profile"))),"Went back to another profile");
  // Opened or closed while Obscura is connecting: decide once it is connected.
  a=new Auto();u=a.E.User;u.Set("AppProfiles","[{\"app\":\"game"+exe+"\",\"profile\":\"Game\",\"auto\":true}]");a.E.Profiles.Set("Travel","{}");a.E.Profiles.Set("Game","{}");u.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Travel\"}");Func<string> went=()=>string.Join(",",a.Sent.Select(x=>x.S("profile")));
  a.P.Running=new List<string>{"game"};a.A.Programs(Trying,0,t);Same("",went(),"Switched while connecting");for(int i=1;i<8;i++)a.A.Programs(OnX,0,t.AddSeconds(i));Same("Game",went(),"Opened while connecting");
  u.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Game\"}");a.P.Running.Clear();a.A.Programs(Trying,0,t.AddSeconds(20));for(int i=1;i<8;i++)a.A.Programs(OnX,0,t.AddSeconds(20+i));Same("Game,Travel",went(),"Closed while connecting");
  // Connecting in another way ends a wait, and is not called a busy connection. Nothing is done for a VPN that ends up off.
  a.P.Running=new List<string>{"game"};u.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Travel\"}");a.Clear();a.A.Programs(OnX,9e6,t);a.A.Programs(Trying,0,t.AddSeconds(1));a.A.Programs(OnX,0,t.AddSeconds(2));Must(!a.A.Waiting && a.A.Note=="","Went on after another choice: "+a.A.Note);
  a.Clear();a.A.Programs(Trying,0,t);a.A.Programs(Off1,0,t.AddSeconds(1));a.A.Programs(OnX,0,t.AddSeconds(9));Must(!a.A.Waiting && a.Sent.Count==0,"Switched for a VPN that was off");
 }
 static void TestSchedule(){
  var a=new Auto();var t=a.T;var items=Js.Rows(Js.Parse("[{\"id\":\"a\",\"time\":\"20:00\",\"days\":\"1000000\",\"kind\":\"connect\",\"profile\":\"Travel\",\"on\":true},{\"id\":\"b\",\"time\":\"23:55\",\"days\":\"0000001\",\"kind\":\"dns\",\"provider\":\"quad9\",\"on\":true}]"));string stamp;
  Func<DateTime,string,string> due=(at,done)=>Automation.Due(items,at,Js.Parse(done),out stamp).S("id");
  Same("a",due(t.AddMinutes(9),""),"Not due");foreach(int m in new[]{10,-1,1440})Same("",due(t.AddMinutes(m),""),"At the wrong time");Same("b",due(new DateTime(2026,12,21,0,3,0),""),"Lost over midnight");Same("",due(t,"{\"a\":\"2026-12-21 20:00\"}"),"Ran twice");
  foreach(var bad in new[]{"\"time\":\"25:00\"","\"days\":\"1\"","\"kind\":\"dns\",\"provider\":\"network\"","\"kind\":\"run\"","\"profile\":\"a.b\"","\"on\":false","\"id\":\"../x\""}){
   var x=Js.Object("{\"id\":\"a\",\"time\":\"20:00\",\"days\":\"1111111\",\"kind\":\"connect\",\"profile\":\"Travel\",\"on\":true}");foreach(var f in Js.Object("{"+bad+"}"))x[f.Key]=f.Value?.DeepClone();Must(Automation.Due(new List<JsonObject>{x},t,null,out stamp)==null,"Bad schedule accepted: "+bad);
  }
  a.E.User.Set("Schedules",Js.Of(items));a.Accept=false;a.A.Schedule(Off1,"",t);a.Accept=true;for(int i=0;i<4;i++)a.A.Schedule(Off1,"",t.AddMinutes(i));Must(a.Sent.Count==1 && a.Sent[0].S("profile")=="Travel" && a.Sent[0].S("about")=="20:00","Must run once, and wait its turn");
  a.E.User.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Travel\"}");a.E.User.Delete("ScheduleRuns");a.A.Schedule(OnX,"",t);Same(1,a.Sent.Count,"Reconnected to the profile already in use");
 }
 static void TestRotation(){
  var a=new Auto();var t=a.T;var u=a.E.User;a.E.Profiles.Set("Travel","{}");u.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Travel\"}");Action<double,DateTime> go=(b,at)=>a.A.Rotate(OnX,b,at);
  go(0,t);Must(a.A.RotateAt==null,"Rotates while turned off");u.Set("RotateHours","4");go(0,t);Same(new DateTimeOffset(t.AddHours(4)).ToUnixTimeMilliseconds(),a.A.RotateAt,"Time of the next exit");for(int i=0;i<200;i++)go(0,t.AddHours(3));Same(0,a.Sent.Count,"Rotated early");
  a.New();for(int i=0;i<300;i++)go(120000,t.AddHours(4));Same(0,a.Sent.Count,"Interrupted a call");a.A.App="game.exe";for(int i=0;i<200;i++)go(0,t.AddHours(4));Same(0,a.Sent.Count,"Interrupted a program with its own profile");
  a.A.App="";for(int i=1;i<6;i++)go(0,t.AddHours(4).AddSeconds(i));Must(a.Sent.Count==1 && a.Sent[0].Is("newExit") && a.Sent[0].S("profile")=="Travel" && a.Sent[0].S("why")=="rotate","Must move once, within the same profile");
  a.Clear();u.Set("RotateFrom","{\"exit\":\"x1\",\"time\":"+new DateTimeOffset(t).ToUnixTimeMilliseconds()+"}");Func<int,double> burst=i=>i%10==9?9e6:0;for(int i=0;i<200;i++)go(burst(i),t.AddMinutes(269));Same(0,a.Sent.Count,"Used a short gap too early");
  for(int i=0;i<300;i++)go(120000,t.AddMinutes(271));for(int i=0;i<7;i++)go(0,t.AddMinutes(271));go(120000,t.AddMinutes(271));Same(0,a.Sent.Count,"Interrupted a call that was late to move");for(int i=0;i<200;i++)go(burst(i),t.AddMinutes(272));Same(1,a.Sent.Count,"Background traffic must not stop the move for ever");
  a.Clear();u.Set("RotateFrom","{\"exit\":\"x1\",\"time\":"+new DateTimeOffset(t).ToUnixTimeMilliseconds()+"}");go(0,t.AddHours(14));Same(new DateTimeOffset(t.AddHours(18)).ToUnixTimeMilliseconds(),a.A.RotateAt,"A night with the PC off counted as time on the exit");
 }
 static void TestHistory(){
  var a=new Auto();var t=a.T;var e=a.E;var ok=new Health();var seen=new Engine.Seen();
  Func<string,string,string,Health,string,bool,string> kinds=(s,srv,kill,q,bl,ex)=>string.Join(",",e.Changes(seen,s,srv,"City",kill,q,bl,ex).Select(x=>x.Item1));
  foreach(var s in "connected a on - 0 |connecting - blocking - 0 drop,blocking|connecting - blocking - 0 |connected b on - 0 back|connecting - on - 1 |connected c on - 1 |connected c on - 0 |connected d on - 0 moved|disconnected - off - 0 off|connecting - off - 0 |connected d on - 0 on|disconnected - off Exit 0 strict".Split('|')){
   var x=s.Split(' ');Same(x[5],kinds(x[0],x[1]=="-"?"":x[1],x[2],ok,x[3]=="-"?"":x[3],x[4]=="1"),"Timeline: "+s);
  }
  kinds("connected","a","on",ok,"",false);var bad=new Health{State="slow",Reason="loss",Failed=3,Window=5};Same("loss",kinds("connected","a","on",bad,"",false),"Loss");Same("",kinds("connected","a","on",ok,"",false),"Over");Same("",kinds("connected","a","on",bad,"",false),"A flapping warning is noted once");
  string log=Path.Combine(e.Data,"events.ndjson");File.WriteAllText(log,string.Concat(Enumerable.Repeat("{\"k\":\"drop\",\"t\":1,\"server\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}\n",4000)));e.Event("back",Js.Make(("server","nl-ams")));Same(501,File.ReadAllLines(log).Length,"The timeline grows without limit");e.User.Set("Timeline","0");e.Event("off",new JsonObject());Same(501,File.ReadAllLines(log).Length,"Wrote to a timeline that is off");
  // Days
  var l=new Ledger(e.User);foreach(var s in "connected,a,0,0 connected,a,1,0 connecting,,2,0 connected,b,3,0 connecting,,4,1 disconnected,,5,0 connected,b,4000,0".Split(' ')){var x=s.Split(',');l.Moment(t.AddSeconds(int.Parse(x[2])),x[0],x[1],x[3]=="1");}
  l.Add("a",30,t);l.Add("a",null,t);Must(l.Today.Up==2 && l.Today.Off==3 && l.Today.Drops==1,"Wrong day: "+l.Today.Up+" "+l.Today.Off+" "+l.Today.Drops);l.Save(t);l.Moment(t.AddSeconds(4001),"connected","b",false);l.Save(t);var d=e.User.Rows("Days");
  Must(d.Count==1 && d[0].L("up")==3 && d[0].L("drops")==1 && d[0].L("fail")==1 && d[0].O("exits").L("b")==2,"Days not added up: "+Js.Text(d[0]));l.Moment(new DateTime(2026,12,21,23,59,59),"connected","b",false);l.Moment(new DateTime(2026,12,22,0,0,1),"connected","b",false);l.Save(t);Same(2,e.User.Rows("Days").Count,"Midnight starts a new day");
  Same(35,Ledger.MergeDay(Enumerable.Range(0,61).Select(i=>Js.Make(("d",t.AddDays(-i).ToString("yyyy-MM-dd")),("up",1))).ToList(),new Ledger.Day{D="2026-12-21"}).Count,"History grows without limit");
  var evening=Enumerable.Range(0,20).SelectMany(i=>new[]{new Ledger.Reading{Exit="nl-ams",Part=5,Ms=90},new Ledger.Reading{Exit="nl-ams",Part=2,Ms=20},new Ledger.Reading{Exit="de-fra",Part=5,Ms=40}}).Append(new Ledger.Reading{Exit="be-bru",Part=5,Ms=5});var hours=Ledger.MergeHours(new List<JsonObject>(),evening,"2026-12-21");var scores=Ledger.Scores(hours,t);
  Must(scores["nl-ams"].Busy && !scores["de-fra"].Busy && !scores.ContainsKey("be-bru"),"Evening slowdown not learned, or learned from one reading");Same(0,Ledger.Scores(hours,t.AddDays(40)).Count,"Used stale readings");
  var order=Engine.LearnedOrder(new[]{"nl-ams","de-fra","be-bru"}.Select(n=>new Ranked{Exit=new Server{Id="mullvad-"+n,Name=n}}).ToList(),new JsonObject(),0,scores).OrderBy(x=>x.Score).First();Same("de-fra",order.Exit.Name,"The slow evening exit was preferred");
  for(int i=0;i<3;i++)hours=Ledger.MergeHours(hours,Enumerable.Range(0,100).Select(k=>new Ledger.Reading{Exit="nl-ams",Part=5,Ms=20}),"2026-12-21");Must(Math.Abs(hours.First(h=>h.S("x")=="nl-ams" && h.L("b")==5).N("ms").Value-20)<20,"An exit that improved stays marked as slow");
  // Health
  // One of three limits. Numbers from before 1.7.0, and ones that cannot be right, count as the nearest or as Normal.
  foreach(var (percent,extra,level) in new[]{("","",1),("50","20",1),("60","25",1),("0","5",0),("25","10",0),("100","40",2),("300","500",2),("x","9999",1)})Same(level.ToString(),SlowLimit.Level(percent,extra).ToString(),"The limit for "+percent+" % and "+extra+" ms");
  Func<string,string> health=v=>{var h=Health.Of(v.Split(' ').Select(x=>x=="-"?(double?)null:double.Parse(x)).ToList());return h.State+h.Reason;};
  Same("ok",health("30 30 30 90 90 90 90"),"Before 8 samples");Same("slowlatency",health("30 30 30 90 90 90 90 90"),"Slow");Same("slowloss",health("30 30 30 30 30 - 30 - -"),"Loss");Same("ok",health("30 30 30 60 60 60 60 60"),"Within the limit");Same("ok",health("- - - - - 30 30 30 31"),"Failed first, fine now");
  var keep=new List<double?>{10,11,12};for(int i=0;i<60;i++)Health.Add(keep,50);Must(keep.Count==40 && keep[0]==10 && keep[2]==12,"The baseline was forgotten");
 }
 // The monitor itself, for a few looks
 static void TestMonitor(){
  Func<FakePlatform,int,Action<int,Engine>,Engine> watch=(p,looks,each)=>{
   var e=Make(p);e.StatusFile=Path.Combine(e.Data,"state.json");e.HeartbeatFile=Path.Combine(e.Data,"heartbeat");int n=0;e.KeepWatching=()=>{File.WriteAllText(e.HeartbeatFile,"");File.SetLastWriteTime(e.HeartbeatFile,p.Now);each(n,e);return n++<looks;};e.Monitor();return e;};
  // Strict mode: a hop in the wrong country ends the connection.
  var x=new FakePlatform();x.Entry=FakePlatform.Entries[2];string blocked="";var m=watch(x,3,(n,e)=>{if(n==0)e.Machine.Set("RelayPolicy","{\"only\":\"\",\"exclude\":\"GB\",\"split\":false,\"strict\":true,\"exitCountry\":\"DE\"}");else if(blocked=="")blocked=Status(e).S("blocked");});Must(x.Sent.Contains("setTunnelArgs") && blocked=="Entry mismatch","Strict monitor did not disconnect: "+blocked);
  // Never while a job is running
  x=new FakePlatform{Busy=true};x.Entry=FakePlatform.Entries[2];watch(x,3,(n,e)=>{if(n==0)e.Machine.Set("RelayPolicy","{\"only\":\"\",\"exclude\":\"GB\",\"split\":false,\"strict\":true,\"exitCountry\":\"DE\"}");});Must(!x.Sent.Contains("setTunnelArgs"),"Got in the way of a job");
  // A linked network gets its profile once.
  x=new FakePlatform{Network="Work"};int jobs=0;m=watch(x,60,(n,e)=>{if(n==0){e.User.Set("Networks","[{\"network\":\"Work\",\"profile\":\"EU\"}]");e.Profiles.Set("EU","{}");}string f=Path.Combine(e.Data,"request.json");if(File.Exists(f)){Same("EU",Js.Object(File.ReadAllText(f)).S("profile"),"Profile");jobs++;File.Delete(f);}});Same(1,jobs,"Jobs for a linked network");
  // The kill switch starts with a connection, holds when the VPN drops, and filters nobody asked for go.
  foreach(var c in new[]{(true,false,"connected",0,"on"),(true,true,"connected",0,"ready"),(true,false,"connecting",40,"blocking"),(true,false,"disconnected",0,"ready"),(false,false,"connected",40,"off")}){
   x=new FakePlatform{Vpn=c.Item3,Filters=c.Item4};if(c.Item3!="connected")x.Exit=x.Entry=null;m=watch(x,1,(n,e)=>{e.Machine.Set("KillSwitch","{\"on\":"+(c.Item1?"true":"false")+",\"lan\":true}");if(c.Item2)File.WriteAllText(Path.Combine(e.Data,"run.json"),"{\"pid\":1,\"time\":"+x.Unix+"}");});Same(c.Item5,Status(m).S("killSwitch"),"Kill switch "+c);
  }
  // Never the account number, and latency goes into the history once per reading.
  x=new FakePlatform();m=watch(x,45,(n,e)=>{});string all=File.ReadAllText(m.StatusFile);Must(!all.Contains("1234567890123456") && Status(m).O("obscura").Is("signedIn"),"The account number got out");Same(3,m.RouteSamples().Count,"Samples in 45 seconds");Must(Status(m).L("ms")==50 && Status(m).S("route")=="No target","State: "+all);
  // The exit changes during a slow reading: the old one is not shown any more, and does not get the reading.
  x=new FakePlatform();var shown=new List<string>();x.Site=u=>{if(x.Exit==FakePlatform.Exits[0]){x.Seconds+=2;x.Exit=FakePlatform.Exits[1];}return "loc=FR\n";};m=watch(x,4,(n,e)=>{if(File.Exists(e.StatusFile))shown.Add(Status(e).S("server"));});Must(shown.Count>0 && shown.All(z=>z=="new-exit") && m.RouteSamples().All(z=>z.S("server")!="old-exit"),"Showed "+string.Join(",",shown));
  // In the terminal: a slow connection moves once in ten minutes.
  x=new FakePlatform();var t=Make(x);int looks=0,moves=0;t.WhenSlow=()=>moves++;var began=x.Now;t.KeepWatching=()=>{if((x.Now-began).TotalMinutes>4)x.Site=u=>null;looks++;return (x.Now-began).TotalMinutes<12;};t.Monitor();Same(1,moves,"Moves in 8 slow minutes");
  // Stops when nobody is there.
  x=new FakePlatform();var last=Make(x);last.HeartbeatFile=Path.Combine(last.Data,"none");last.Monitor();checks++;
 }

 // ---- DNS
 static void TestDns(){
  var w=new FakeWinDns();var p=new FakePlatform{Dns1=w};var e=Make(p);Func<string,DnsChoice> of=j=>DnsChoice.Of(e,J(j));Func<string,DnsChoice> named=n=>DnsChoice.Of(e,Js.Make(("provider",n)));
  foreach(var x in DnsList.All){var c=named(x.Id);Must(x.Servers.Length==2 && Regex.IsMatch(x.Tls,@"\A[a-z0-9.-]+\.[a-z0-9]+\z") && c.Template.StartsWith("https://") && c.Servers[0]==x.Servers[0],"Bad preset "+x.Id);}Same(13,DnsList.Listed.Length,"Listed");
  foreach(var bad in new[]{"{\"provider\":\"nope\"}","{\"provider\":\"\"}","{\"provider\":\"nextdns\",\"id\":\"12345\"}","{\"provider\":\"nextdns\",\"id\":\"abcdef\\nx\"}","{\"provider\":\"controld\",\"id\":\"ab/../c\"}","{\"provider\":\"controld\",\"id\":\"abc';x\"}","{\"provider\":\"custom\"}","{\"provider\":\"nextdns\"}","{\"provider\":\"spread\",\"providers\":\"dnssb\"}","{\"provider\":\"spread\",\"providers\":\"dnssb,nope\"}","{\"provider\":\"spread\",\"providers\":\"dnssb,dnssb\"}"})Refused(()=>of(bad),bad);
  foreach(var bad in new[]{("1.2.3",""),("9.9.9.9;8.8.8.8",""),("",""),("9.9.9.9","http://x/dns"),("9.9.9.9","https://x/d'; calc"),("fe80::1%4","")})Refused(()=>DnsChoice.CheckCustom(new[]{bad.Item1},bad.Item2),bad.ToString());
  Same("https://dns.nextdns.io/abcdef/My--PC",of("{\"provider\":\"nextdns\",\"id\":\"ABCDEF\",\"device\":\"My PC!\"}").Template,"NextDNS");Same("https://dns.controld.com/abcd1234/My-PC",of("{\"provider\":\"controld\",\"id\":\"abcd1234\",\"device\":\"My PC\"}").Template,"Control D");
  e.Machine.Set("DnsCustom","{\"servers\":[\"9.9.9.10\"],\"template\":\"\"}");Same("9.9.9.10",of("{\"provider\":\"custom\",\"servers\":[\"6.6.6.6\"]}").Servers[0],"A request supplied its own custom servers");
  // Which provider can use what. A device name, a filter in the address and an unusual port must never get lost on the way.
  Func<DnsChoice,string> ways=c=>string.Join("; ",WindowsDns.Ways(c).Select(x=>x.S("via")+" "+x.S("name")+" "+x.S("host")+x.S("path")));
  foreach(var x in DnsList.All){string s=ways(named(x.Id));Must(s.EndsWith("https  "+x.Template.Substring(8)+"; tls "+x.Tls+" ") && s.StartsWith("quic ")==Regex.IsMatch(x.Id,"^(controld|adguard|quad9|nextdns)"),x.Id+": "+s);}
  Same("quic abcdef.dns.nextdns.io dns.nextdns.io/abcdef; https  dns.nextdns.io/abcdef; tls abcdef.dns.nextdns.io ",ways(of("{\"provider\":\"nextdns\",\"id\":\"abcdef\"}")),"NextDNS profile");Same("https  dns.nextdns.io/abcdef/My--PC",ways(of("{\"provider\":\"nextdns\",\"id\":\"abcdef\",\"device\":\"My PC\"}")),"NextDNS device");
  foreach(var x in new[]{("https://dns.example.com/dns-query{?dns}",1),("https://dns.example.com:8443/dns-query",0),("https://dns.example.com/q?key=1",0),("",0)})Same(x.Item2,WindowsDns.Ways(new DnsChoice{Provider="custom",Servers=new[]{"9.9.9.9"},Template=x.Item1}).Count,"Custom address "+x.Item1);Same(0,WindowsDns.Ways(new DnsChoice{Provider="custom",Servers=new[]{"192.168.1.5"},Template="https://dns.example.com/dns-query"}).Count,"dnsproxy outside the VPN");
  // Set, look, switch and remove. An address Windows already knew keeps its old settings afterwards.
  string quad="9.9.9.9;149.112.112.112";e.SetDns(named("quad9"));var i=e.D.Info();Must(w.Rule1==quad && w.Doh["9.9.9.9"].Auto && i.S("provider")=="quad9" && i.Is("encrypted") && i.S("health")=="checking","After setting: "+Js.Text(i));
  w.Doh["9.9.9.9"].Fallback=true;Must(!e.D.Info().Is("encrypted"),"Called encrypted with plain fallback allowed");w.Doh["9.9.9.9"].Fallback=false;Must(e.SameDns(named("quad9")) && !e.SameDns(named("adguard")),"Same DNS check");
  e.SetDns(named("controld-p2"));Must(!w.Doh["9.9.9.9"].Auto && !w.Doh.ContainsKey("149.112.112.112") && w.Doh.ContainsKey("76.76.2.11") && !w.Exposed,"Old provider left behind");e.Machine.Set("DnsHealth","failing");e.Machine.Set("DnsCheckedAt",p.Unix.ToString());Same("failing",e.D.Info().S("health"),"Failure not reported");
  w.Rule1="100.64.0.1";Must(e.D.Info().S("health")=="applying" && !e.D.Info().Is("encrypted"),"Obscura rewrote the rule");w.Encrypt=false;Refused(()=>e.SetDns(named("quad9")),"encryption on Windows 10");w.Encrypt=true;
  // The kill switch blocks the local network, so DNS there would leave the PC without lookups.
  e.Machine.Set("KillSwitch","{\"on\":true,\"lan\":true}");string had=w.Rule1,approved=e.Machine.Get("DnsCustom");foreach(var ip in new[]{"192.168.1.1","10.0.0.53","172.20.0.1","fd00::1"})Refused(()=>e.DnsAction("custom",Js.Make(("servers",new[]{"9.9.9.9",ip}),("template",""))),ip+" with the kill switch on");Refused(()=>e.DnsAction("set",J("{\"provider\":\"network\"}")),"the network's DNS");Must(w.Rule1==had && e.Machine.Get("DnsCustom")==approved,"A refused server changed something");e.Machine.Set("KillSwitch","{\"on\":false}");
  // The service
  string proxyFile=WindowsDns.ProxyFile;var proxy=new FakeProxy();Func<int,Action<int>,List<string>> keep=(passes,each)=>{
   var seen=new List<string>();var k=new DnsKeeper(e,w,proxy);k.FindEdges=z=>new List<Edge>();for(int n=1;n<=passes;n++){try{if(!k.Pass())break;}catch(Exception){}p.Seconds+=20;each(n);seen.Add(w.Rule1);}return seen;};Action<int> no=n=>{};
  WindowsDns.ProxyFile="/none";e.SetDns(named("quad9"));w.Rule1="100.64.0.1";keep(6,no);Must(w.Rule1==quad && e.Machine.Text("DnsHealth")=="ok","Not applied again after a reconnect");w.Answer=n=>null;keep(14,no);Must(e.Machine.Text("DnsHealth")=="failing" && w.Rule1==quad,"A failing provider must be reported, not replaced");w.Answer=n=>true;
  e.D.Pause(5);Must(w.Rule1==Places.Mullvad && e.D.Info().S("health")=="paused","Not paused");keep(2,no);Same(Places.Mullvad,w.Rule1,"Ended the pause early");e.Machine.Set("DnsPausedUntil","0");keep(2,no);Same(quad,w.Rule1,"Filter did not come back");
  w.Rule1=null;keep(2,no);Must(w.Rule1==null,"Created a rule while disconnected");Refused(()=>e.D.Pause(5),"pausing while disconnected");w.Rule1="100.64.0.1";e.SetDns(named("obscura"));Must(!w.Exists && w.Rule1=="100.64.0.1" && !w.Doh.ContainsKey("149.112.112.112"),"Obscura DNS not restored");
  e.D.Pause(5);Must(w.Exists && e.D.Info().S("provider")=="obscura" && e.D.Info().S("health")=="paused","Own filters not paused");e.Machine.Set("DnsPausedUntil","0");keep(3,no);Must(!w.Exists && w.Rule1=="100.64.0.1","Own filters not restored");w.Rule1=Places.Mullvad;Refused(()=>e.D.Pause(5),"pausing without a filter");
  // dnsproxy: QUIC first, then the other ways, then Windows. Never anything else.
  string there=Path.Combine(Fresh(),"p");File.WriteAllText(there,"");WindowsDns.ProxyFile=there;Action<string> reset=works=>{proxy.Up=proxy.Broken=false;proxy.Works=works;proxy.Log="";w.Rule1="100.64.0.1";};
  reset("quic https");e.SetDns(named("quad9"));Must(w.Rule1==quad && e.D.Info().S("via")=="" && e.D.Info().Is("encrypted"),"Windows does not answer first");keep(6,no);i=e.D.Info();Must(w.Rule1==Places.Listener && i.S("via")=="quic" && i.Is("encrypted") && i.S("health")=="ok" && i.S("servers")==quad,"QUIC: "+Js.Text(i));Same("quic 9.9.9.9+149.112.112.112 dns.quad9.net dns.quad9.net/dns-query;",proxy.Log,"Started");
  reset("https");keep(2,no);Must(w.Rule1==Places.Listener && e.D.Info().S("via")=="https","Not over HTTPS when QUIC is blocked");reset("");keep(2,no);Must(w.Rule1==quad && e.D.Info().S("via")=="windows" && e.D.Info().Is("encrypted") && !proxy.Up,"Windows did not take over");reset("quic");proxy.Broken=true;keep(2,no);Same(quad,w.Rule1,"A dnsproxy that cannot start");reset("tls");keep(2,no);Same("tls",e.D.Info().S("via"),"TLS before Windows");
  reset("");keep(8,n=>{if(n==2)proxy.Works="quic";});Same(Places.Listener,w.Rule1,"No second chance");reset("quic https");var s5=keep(7,n=>{if(n==5)proxy.Stop();});Must(s5[6]==Places.Listener && proxy.Log.Split(';').Length==3,"Not started again: "+string.Join(" ",s5));reset("quic https");s5=keep(9,n=>{if(n==2)proxy.Stop();});Must(s5[2]==quad && s5.Last()==Places.Listener,"After a crash: "+string.Join(" ",s5));
  reset("quic https");s5=keep(40,n=>{if(n==4)proxy.Works="https";if(n==20)proxy.Works="";});Must(Regex.IsMatch(proxy.Log,"^quic [^;]+;https ") && s5[18]==Places.Listener && s5.Last()==quad && s5.All(z=>z==quad || z==Places.Listener),"QUIC stopped: "+proxy.Log+" "+string.Join(" ",s5));
  reset("quic");keep(5,n=>{if(n==2)w.Rule1="100.64.0.1";});Must(w.Rule1==Places.Listener && proxy.Log.Split(';').Length==3,"Not started afresh after a reconnect");
  // The speed test asks the providers themselves, never Hopscura's own listener.
  e.Machine.Delete("DnsPausedUntil");e.SetDns(of("{\"provider\":\"nextdns\",\"id\":\"abcdef\"}"),false);w.Rule1=Places.Listener;var asked=new Dictionary<string,string>();e.MeasureDns=(srv,tls,n,times,src)=>{asked[tls]=srv;return new List<double>{9,2,3,4,5,6};};var rows=e.DnsSpeed();Must(asked["dns.nextdns.io"]=="45.90.28.0" && rows.Count==7 && rows[0].N("ms")==4 && !asked.ContainsValue(Places.Listener),"The speed test asked "+asked["dns.nextdns.io"]+" for NextDNS");
  e.Machine.Set("DnsEdges","193.32.126.240;45.90.28.0");e.DnsSpeed();Same("193.32.126.240",asked["dns.nextdns.io"],"The nearest NextDNS server");
  // The leak check knows the servers of every provider that lookups are spread over, because a slow one is joined by the next.
  e.SetDns(of("{\"provider\":\"spread\",\"providers\":\"dnssb,quad9,cloudflare\"}"),false);w.Rule1=Places.Listener;var each=new List<string>();e.MeasureDns=(srv,tls,n,times,src)=>{lock(each)each.Add(srv+" "+tls);if(tls=="dot.sb")throw new IOException("slow");return new List<double>{9};};e.D.ProviderServers(new string('a',24));
  Same("1.1.1.1 cloudflare-dns.com,185.222.222.222 dot.sb,9.9.9.9 dns.quad9.net",string.Join(",",each.OrderBy(x=>x,StringComparer.Ordinal)),"Providers the leak check asked");
  // Spreading, and providers that were removed
  e.SetDns(named("obscura"));foreach(var x in new[]{("dnssb,ledns,ffmuc",DnsList.Usual),("dnssb,ledns,quad9","dnssb,quad9"),("controld-hagezi-pro,dns4eu",DnsList.Usual)}){e.User.Set("DnsSpread",x.Item1);Same(x.Item2,string.Join(",",named("spread").Over),"Saved list "+x.Item1);}
  w.Started=()=>{if(w.Rule1!=null)w.Rule1=Places.Listener;};e.DnsAction("set",J("{\"provider\":\"spread\",\"providers\":\"dnssb,quad9,controld-p0\"}"));i=e.D.Info();Must(i.S("relay")=="spread" && i.Is("encrypted") && i.S("over")=="DNS.SB, Quad9, Control D Free","Spread: "+Js.Text(i));string key=e.Machine.Text("DnsSpreadKey");e.DnsAction("set",J("{\"provider\":\"spread\"}"));Same(key,e.Machine.Text("DnsSpreadKey"),"Sites would move to other providers");
  w.Started=()=>e.Machine.Set("DnsError","port in use");w.Rule1="100.64.0.1";Refused(()=>e.DnsAction("set",J("{\"provider\":\"oblivious\"}")),"a service that did not start");Must(w.Rule1=="100.64.0.1" && !w.Exists,"DNS left pointing at a service that did not start");WindowsDns.ProxyFile=proxyFile;
  // Edges from two companies
  Same("a-1,b-2",string.Join(",",Edge.Pick(new[]{new Edge{Name="b-2",Ms=9},new Edge{Name="a-1",Ms=1},new Edge{Name="a-3",Ms=2}}).Select(x=>x.Name)),"Nearest servers");
  // What Linux hands to dns-rules
  var lines=LinuxDns.LinesOf(named("spread"),()=>key);Must(lines.Contains("mode=spread") && lines.Contains("key="+key) && lines.Any(l=>l.StartsWith("up=dnssb|185.222.222.222,45.11.45.11|dot.sb|")),"Lines: "+string.Join("\n",lines));Same("up=nextdns|45.90.28.0,45.90.30.0|My--PC-abcdef.dns.nextdns.io|",LinuxDns.LinesOf(of("{\"provider\":\"nextdns\",\"id\":\"abcdef\",\"device\":\"My PC\"}"),()=>key).Last(),"The device in the name");
 }
 // The relay itself, on a loopback port, with made-up providers. Nothing leaves this computer.
 static void TestRelay(){
  Same("f938558b5d72f1a23810b4be2ab4f84331acc02fc97babc53a52ae8218a355a96d8770ac83d07bea87e13c512a",DnsRelay.SealWith("52c4a758a802cd8b936eceea314432798d5baf2d7e9235dc084ab1b9cfa2f736","37fda3567bdbd628e88668c3c8d7e97d1d1253b6d4ea6d44c150f741f1bf4431","3948cfe0ad1ddb695d780e59077195da6c56506b027329794ab02bca80815c4d","4f6465206f6e2061204772656369616e2055726e","436f756e742d30","4265617574792069732074727574682c20747275746820626561757479"),"The published example of RFC 9180");
  foreach(var x in new[]{("www.example.com","example.com"),("a.b.news.co.uk","news.co.uk"),("Example.COM.","example.com"),("localhost","localhost"),("cdn.site.de","site.de")})Same(x.Item2,DnsRelay.SiteOf(x.Item1),"Site");
  var ups=new[]{"a","b","c"}.Select(k=>new DnsUpstream{Key=k,Addresses=new[]{"127.0.0.1"},Tls="provider.invalid"}).ToArray();Refused(()=>DnsRelay.Start("0.0.0.0",5300,ups,null,true,new byte[]{1}),"listening for the whole network");
  int port;using(var free=new UdpClient(new IPEndPoint(IPAddress.Loopback,0)))port=((IPEndPoint)free.Client.LocalEndPoint).Port;string down="";var asked=new List<string>();
  // A reconnect gives the VPN another address. The old one is gone at once, and a lookup from it fails.
  int reads=0;string vpn="192.0.2.1";var real=DnsRelay.Adapter;DnsRelay.Adapter=()=>{reads++;return IPAddress.Parse(vpn);};
  DnsRelay.Source();vpn="127.0.0.1";Same("127.0.0.1",DnsRelay.Source().ToString(),"The VPN's address after a reconnect");for(int i=0;i<5;i++)DnsRelay.Source();Must(reads==2,"The address was read "+reads+" times");DnsRelay.Adapter=real;
  DnsRelay.TestAnswer=(u,q)=>{lock(asked)asked.Add(u.Key);if(u.Key==down)throw new IOException();var r=(byte[])q.Clone();r[2]|=0x80;return r;};DnsRelay.Start("127.0.0.1",port,ups,null,true,new byte[]{1,2,3});
  Func<string,bool> ask=n=>{using(var c=new UdpClient()){c.Client.ReceiveTimeout=6000;c.Connect("127.0.0.1",port);var q=DnsWire.Query(n);c.Send(q,q.Length);IPEndPoint from=null;var r=c.Receive(ref from);return r[0]==q[0] && r[1]==q[1] && (r[3]&15)==0;}};
  for(int i=0;i<4;i++)Must(ask("www.example.com"),"No answer");Must(asked.Distinct().Count()==1,"One site went to several providers: "+string.Join(",",asked));down=asked[0];Must(ask("cdn.example.com") && asked.Last()!=down,"Nobody took over");DnsRelay.TestAnswer=null;
  // Aliases of an answer with an HTTPS record live 0 seconds. Everything else stays as it is.
  Func<int,bool,byte[]> reply=(type,https)=>{var m=new List<byte>{0,1,0x81,0x80,0,1,0,(byte)(https?2:1),0,0,0,0,1,(byte)'a',0,(byte)(type>>8),(byte)type,0,1,0xC0,12,0,5,0,1,0,0,1,44,0,2,0xC0,12};if(https)m.AddRange(new byte[]{0xC0,12,0,65,0,1,0,0,1,44,0,2,0,1});return m.ToArray();};
  Func<byte[],string> life=m=>string.Join(",",m.Skip(25).Take(4));Same("0,0,0,0",life(DnsRelay.AskAliasAgain(reply(65,true))),"Alias before an HTTPS record");Same("0,0,1,44",life(DnsRelay.AskAliasAgain(reply(65,false))),"Alias without one");Same("0,0,1,44",life(DnsRelay.AskAliasAgain(reply(1,true))),"Another kind of lookup");
 }

 // ---- What is kept, and requests from a program without rights
 static void TestLog(){
  var e=Make(new FakePlatform());e.LogFile=Path.Combine(e.Data,"run.log");e.Status("start",("text","SECRET"));e.Status("ping",("round",2),("of",5),("ms",31.25),("server","SECRET"),("text","SECRET 192.0.2.7"),("visit","SECRET"),("connected",true));e.Status("connected",("relay","SECRET"),("mode","set"),("killError","SECRET"),("dnsError",""));for(int i=0;i<4;i++)e.Status("connecting",("exit","SECRET"));e.Status("SECRET stage");
  string log=File.ReadAllText(e.LogFile);Must(!Regex.IsMatch(log,"SECRET|192"),"The log kept something personal: "+log);Must(log.Contains("ping round=2 of=5 ms=31.25 connected=true") && log.Contains("connected mode=set killError=true"),"The log lost a step: "+log);Same(1,log.Split('\n').Count(l=>l.Contains("connecting")),"The same step repeated");
  foreach(var bad in new Action[]{()=>{throw new IOException("SECRET at C:\\SECRET");},()=>IPAddress.Parse("SECRET"),()=>e.SetRules(Rules.Make("SECRET","")),()=>{throw new System.ComponentModel.Win32Exception(5,"SECRET");}})try{bad();}catch(Exception x){string at=Engine.PlaceOf(x);Must(Regex.IsMatch(at,@"\A[A-Za-z]{1,80} 0x[0-9a-f]{8}( at [0-9]{1,8}(<[0-9]{1,8}){0,4})?\z"),"Not the place of an error: "+at);}
 }
 // Task Scheduler reads each task's text into a definition that is thrown away. Nothing is registered.
 static void TestTasks(){
  if(!Os.Win)return;
  dynamic s=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));s.Connect();
  foreach(var system in new[]{false,true}){
   dynamic d=s.NewTask(0);d.XmlText=WindowsSetup.TaskXml("About <this> & that",system?"S-1-5-18":Environment.UserDomainName+"\\"+Environment.UserName,system,@"C:\Program Data\a & b.exe","--headless \"x\" --job",system?"PT0S":"PT20M",system?7:4);
   Must((int)d.Principal.RunLevel==1 && (string)d.Actions[1].Path==@"C:\Program Data\a & b.exe" && (string)d.Actions[1].Arguments=="--headless \"x\" --job","A task's program");
   Must((string)d.Settings.ExecutionTimeLimit==(system?"PT0S":"PT20M") && (int)d.Settings.MultipleInstances==2 && !(bool)d.Settings.DisallowStartIfOnBatteries && !(bool)d.Settings.StopIfGoingOnBatteries && (int)d.Settings.Priority==(system?7:4),"A task's settings");
   Same(system?1:0,(int)d.Triggers.Count,"A task's triggers");Must(!system || (int)d.Settings.RestartCount==999 && (string)d.Settings.RestartInterval=="PT1M","The DNS task starts again");
  }
  Same("",WindowsSetup.TaskState("Hopscura no such task"),"A task that is not there");
 }
 // Everything the app sent while Tests/Ui pressed every button in it. The helper must understand all of it.
 static int Sent(string[] lines){
  var said=new SortedDictionary<string,int>();int bad=0;
  foreach(var q in lines){
   var p=new FakePlatform();var e=Make(p);Lists(p,FakePlatform.Entries,FakePlatform.Exits.Select(x=>{x=(JsonObject)x.DeepClone();x["provider_id"]=x.S("id");return x;}).ToArray(),Mull(FakePlatform.Exits.Select(x=>M(x.S("id"))).ToArray()));
   var want=Js.Object(q);if(want.S("profile")!="")e.Profiles.Set(want.S("profile"),"{\"where\":\"Abroad\",\"countries\":\"\",\"exclude\":\"FR\",\"relay\":{\"only\":\"\",\"exclude\":\"FR\"},\"privacy\":true,\"test\":false}");
   File.WriteAllText(Path.Combine(e.Data,"request.json"),q);Job.Run(e);var s=Status(e);string end=s.S("stage")=="error"?"error: "+s.S("text"):s.S("stage");
   end=Regex.Replace(end,"exits in .+ that match","exits in X that match");said[end]=said.TryGetValue(end,out int n)?n+1:1;
   if(Regex.IsMatch(s.S("text"),"^(Unknown|Invalid|Not an exit|Cannot clear)|must be|unexpected",RegexOptions.IgnoreCase)){bad++;Console.WriteLine("REFUSED "+q+" "+s.S("text"));}
  }
  foreach(var x in said)Console.WriteLine(x.Value+"\t"+x.Key);
  Console.WriteLine(lines.Length+" requests, "+bad+" refused");return bad==0?0:1;
 }
 static void TestRequests(){
  foreach(var bad in "{\"action\":\"connect\",\"countries\":\"SECRET 192.0.2.7\",\"why\":\"program\",\"about\":\"SECRET.exe\"}|{\"action\":\"connect\",\"profile\":\"SECRET name!\"}|{\"action\":\"connectExit\",\"exit\":\"SECRET;x\"}|{\"action\":\"SECRET\"}|{\"action\":\"dns\",\"mode\":\"custom\",\"provider\":\"SECRET\",\"servers\":[\"SECRET\"]}|{\"action\":\"killswitch\",\"mode\":\"SECRET\"}|{\"action\":\"obscura\",\"name\":\"SECRET\"}|{\"action\":\"firewall\",\"mode\":\"SECRET\"}|{\"action\":\"connect\",\"excludeHosts\":\"SECRET;$(x)\"}|{\"action\":\"connect\",\"entryServer\":\"SECRET';\"}|{\"action\":\"connect\",\"bothHops\":\"SECRET\"}|{\"action\":\"connect\",\"relayCountries\":\"SECRET\"}|SECRET".Split('|')){
   var p=new FakePlatform();var e=Make(p);File.WriteAllText(Path.Combine(e.Data,"request.json"),bad);Same(1,Job.Run(e),"Accepted: "+bad);Same("error",Status(e).S("stage"),bad);Must(!p.Sent.Contains("setTunnelArgs"),"A bad request reached Obscura: "+bad);
   string kept=File.ReadAllText(Path.Combine(e.Data,"last-run.log"))+Files.TryRead(Path.Combine(e.Data,"events.ndjson"));Must(!Regex.IsMatch(kept,"SECRET|192\\.0"),"Something personal was kept: "+kept);Must(Regex.IsMatch(kept,@"(?m)^error [A-Za-z]+ 0x[0-9a-f]{8}"),"The log of a failed run is not useful: "+kept);
  }
  // Good ones: connect, cancel in time, and what the timeline says
  Func<string,FakePlatform,Engine> run=(q,p)=>{var e=Make(p);Lists(p,FakePlatform.Entries,FakePlatform.Exits.Select(x=>{x=(JsonObject)x.DeepClone();x["provider_id"]=x.S("id");return x;}).ToArray(),Mull(FakePlatform.Exits.Select(x=>M(x.S("id"))).ToArray()));File.WriteAllText(Path.Combine(e.Data,"request.json"),q);Job.Run(e);return e;};
  var fp=new FakePlatform();var ok=run("{\"action\":\"connect\",\"where\":\"International\",\"privacyMode\":true,\"countries\":\"FR\",\"origin\":\"desktop\",\"why\":\"schedule\",\"about\":\"08:30\"}",fp);Must(Status(ok).S("stage")=="connected" && fp.Exit.S("country_code")=="fr" && Status(ok).S("origin")=="desktop","Connect: "+Js.Text(Status(ok)));var ev=Js.Object(File.ReadAllText(Path.Combine(ok.Data,"events.ndjson")));Must(ev.S("k")=="connected" && ev.S("why")=="schedule" && ev.S("about")=="08:30","Timeline: "+Js.Text(ev));Must(ok.User.Object("ActiveProfile").S("exit")==fp.Exit.S("id") && Js.Object(File.ReadAllText(Path.Combine(ok.Data,"run.json"))).Has("done"),"Not noted");
  fp=new FakePlatform();ok=run("{\"action\":\"connectExit\",\"exit\":\"new-exit\"}",fp);Same("new-exit",fp.Exit.S("id"),"A favourite");fp=new FakePlatform();ok=run("{\"action\":\"disconnect\"}",fp);Must(Status(ok).S("stage")=="disconnected" && fp.Vpn=="disconnected","Disconnect");fp=new FakePlatform();ok=run("{\"action\":\"entry\"}",fp);Must(Status(ok).Is("entry") && fp.Entry.S("id")=="AMS-002","New entry");
  fp=new FakePlatform();ok=run("{\"action\":\"obscura\",\"name\":\"quantum\",\"on\":true}",fp);Must(Status(ok).S("stage")=="obscura" && fp.Flags.Is("postQuantumTunnel") && Status(ok).S("text").StartsWith("Post-quantum tunnel is on"),"Setting: "+Js.Text(Status(ok)));fp=new FakePlatform();ok=run("{\"action\":\"obscura\",\"name\":\"smallMtu\",\"on\":true}",fp);Same("error",Status(ok).S("stage"),"A setting this Obscura does not have");
  // Strict mode is kept by a request that says nothing about it, and a skipped server only counts once.
  var q1=new FakePlatform();var e1=Make(q1);e1.Machine.Set("RelayPolicy",StrictRules.Replace("\"split\"","\"skip\":\"LON-001\",\"split\""));var r1=Job.Read(e1,J("{\"action\":\"connect\",\"where\":\"International\"}"));Must(r1.Strict && r1.Separate && r1.InheritedCountry=="DE" && r1.Rules.Skip=="","Strict mode was dropped");r1=Job.Read(e1,J("{\"action\":\"connect\",\"strictCountries\":true,\"countries\":\"FR\"}"));Must(r1.Strict && r1.InheritedCountry=="","A new strict route is held in the old country");
  // The WireGuard key: rules, key, tunnel, in that order, and once for a test of several exits
  q1=new FakePlatform();e1=Make(q1);e1.User.Set("KeyChange","\"connect\"");e1.ConnectExit(new Route(),Row("new-exit"));Same("rotateWgKey,setTunnelArgs",string.Join(",",q1.Sent),"Order");q1.Sent.Clear();e1.TestExits(new Route{Rounds=1,PerVisit=2,SpeedMB=0},new List<Ranked>{Row("new-exit"),Row("other-exit")});Same(1,q1.Sent.Count(x=>x=="rotateWgKey"),"Keys for one test");e1.User.Set("KeyChange","daily");q1.Sent.Clear();e1.ChangeKey(true);Same(0,q1.Sent.Count,"Changed twice in a day");q1.Seconds+=90000;e1.ChangeKey(true);Same(1,q1.Sent.Count,"Daily change");
 }
 static void TestLeaks(){
  Func<string,string,int,JsonObject> check=(six,dns,answers)=>{var p=new FakePlatform();var e=Make(p);e.StatusFile=Path.Combine(e.Data,"status.json");p.Pages["https://am.i.mullvad.net/json"]="{\"ip\":\"1.2.3.4\",\"mullvad_exit_ip\":true}";int asked=0;
   p.Site=u=>u.Contains("2606:")?(six=="none"?null:"x"):u.Contains("ipv6.am.i")?(++asked>=answers?"{\"ip\":\"::1\",\"mullvad_exit_ip\":"+(six=="vpn"?"true":"false")+"}":null):null;var q=new DnsPages{Inside=p,Page=dns};var f=new Engine(q,e.Data,e.User.Folder,e.Machine.Folder){StatusFile=e.StatusFile};f.LeakCheck(true);return Status(f);};
  string good="[{\"ip\":\"10.0.0.1\",\"mullvad_dns\":true}]";foreach(var c in new[]{("none",1,"none"),("vpn",3,"vpn"),("leak",2,"leak"),("vpn",9,"unknown")}){var s=check(c.Item1,good,c.Item2);Must(s.S("ipv6")==c.Item3 && s.Is("mullvad") && s.Is("dnsOk") && s.S("ip")=="","IPv6 "+c+": "+Js.Text(s));}
  Must(!check("none","[{\"ip\":\"6.6.6.6\",\"organization\":\"X\"}]",1).Is("dnsOk"),"A strange DNS server passed");var none=check("none","404",1);Must(none.L("checked")==0 && !none.Is("dnsOk"),"Without the DNS test: "+Js.Text(none));Refused(()=>check("none","500",1),"another error");
 }
 // A slow Oblivious DNS server is joined by the next, and each belongs to another company. All of them are what you chose, and nothing else is.
 static void TestLeaksOblivious(){
  Func<string,bool> passes=ip=>{var p=new FakePlatform();var e=Make(p);p.Pages["https://am.i.mullvad.net/json"]="{\"ip\":\"1.2.3.4\",\"mullvad_exit_ip\":true}";p.Site=u=>null;
   var f=new Engine(new DnsPages{Inside=p,Page="[{\"ip\":\""+ip+"\",\"organization\":\"X\"}]",Backend=new ObliviousDns()},e.Data,e.User.Folder,e.Machine.Folder){StatusFile=Path.Combine(e.Data,"status.json")};f.LeakCheck(true);return Status(f).Is("dnsOk");};
  foreach(var ip in DnsList.Targets().SelectMany(t=>t.Addresses).Concat(new[]{"2a03:94e3:222b::1032","2a0e:6a80:3:669::","2a0f:6284:4300:101::12a5"}))Must(passes(ip),"Oblivious DNS at "+ip+" counts as a leak");
  Must(!passes("6.6.6.6"),"A strange DNS server passed with Oblivious DNS");
 }
 sealed class ObliviousDns:DnsBackend {
  public override DnsChoice Current(out bool temp){temp=false;return new DnsChoice{Provider="oblivious",Relay="oblivious"};}
  public override void Set(DnsChoice c,bool wait){}public override void Remove(){}public override void Pause(int minutes){}public override void Resume(){}
  public override JsonObject Info(){return Js.Make(("provider","oblivious"));}public override bool Works(){return true;}public override void Lookup(string name){}public override List<string> InUse(){return new List<string>();}
 }
 // The leak check asks for a page with a random name.
 sealed class DnsPages:Platform {
  public FakePlatform Inside;public string Page;public DnsBackend Backend=new NoDns();
  public override Task<string> Fetch(string url,int ms){if(!url.Contains("dnsleak/"))return Inside.Fetch(url,ms);if(Page=="404" || Page=="500")return Task.FromException<string>(new System.Net.Http.HttpRequestException("error",null,(HttpStatusCode)int.Parse(Page)));return Task.FromResult(Page);}
  public override string Try(string url,string from,AddressFamily family,int connectMs,int ms,Action<double> connected=null){return Inside.Try(url,from,family,connectMs,ms,connected);}
  public override long Ticks {get{return Inside.Ticks;}}public override void Sleep(int ms){Inside.Sleep(ms);}
  public override bool ObscuraInstalled(){return true;}public override string Service(){return "running";}public override void StartService(){}public override JsonNode Ask(JsonObject c,int t=0){return Inside.Ask(c,t);}public override IWatch Watch(string v){return null;}public override string LogFile {get{return "";}}public override bool MayControl(){return true;}
  public override Adapter Physical(){return null;}public override string NetworkName(){return "";}public override int[] Ping(string s,string[] t,int m,int p){return new int[t.Length];}public override List<string> SavedBlocks(){return null;}public override void SetBlocks(List<string> a){}public override List<string> ActiveBlocks(out bool on){on=false;return new List<string>();}
  public override DnsBackend Dns(Engine e){return Backend;}public override bool JobBusy(){return false;}public override void StartJob(){}
 }
 static void TestSmall(){
  // The log of Obscura: the last race, also when it is long ago in the file
  string log=Path.Combine(Fresh(),"log"),filler=string.Concat(Enumerable.Range(0,9000).Select(i=>"{\"timestamp\":\"2026-12-22T09:00:00Z\",\"message\":\"filler "+i+" "+new string('x',150)+"\"}\n"));
  string race="{\"timestamp\":\"2026-12-22T10:00:00Z\",\"message_id\":\"eech6Ier\"}\n{\"timestamp\":\"2026-12-22T10:00:01Z\",\"message\":\"relay AMS-001 port 443 min rtt is 12ms\"}\n{\"timestamp\":\"2026-12-22T10:00:01Z\",\"message\":\"relay AMS-001 port 53 min rtt is 9ms\"}\n{\"timestamp\":\"2026-12-22T10:00:01Z\",\"message\":\"relay LON-001 port 443 min rtt is 7ms\"}\n{\"timestamp\":\"2026-12-22T10:00:02Z\",\"message_id\":\"Xdbn2PYb\",\"relay.id\":\"AMS-001\",\"relay.port\":\"53\"}\n";
  File.WriteAllText(log,filler+race+filler.Replace("09:00:00","11:00:00"));var r=Race.Last(log,DateTime.MinValue);Must(r!=null && r.Chosen=="AMS-001" && r.Port==53 && r.Servers.Count==2 && r.Servers[1].Value==9,"Race: "+r);Must(Race.Last(log,new DateTime(2026,12,23))==null,"An old race counted");Must(Race.Last(log+"x",DateTime.MinValue)==null,"No log");
  // Where you are
  string tab=Path.Combine(Fresh(),"zone.tab");File.WriteAllText(tab,"# comment\nIN\t+2232+08822\tAsia/Kolkata\nNL\t+5222+00454\tEurope/Amsterdam\n");foreach(var z in "Asia/Kolkata:IN Europe/Amsterdam:NL Asia/Calcutta:IN Europe/Kiev:UA Iceland:IS US/Eastern:US GB:GB UTC: Etc/UTC: IN:".Split(' '))Same(z.Split(':')[1],Countries.OfZone(z.Split(':')[0],tab),"Country of "+z);
  foreach(var c in new[]{("UK","GB"),("England","GB"),("USA","US"),("Netherlands","NL"),("nl","NL"),("ZZ",""),("Nowhere","")})Same(c.Item2,Countries.Of(c.Item1)?.TwoLetterISORegionName??"","Country "+c.Item1);Refused(()=>Countries.Set("DE,Germany","x"),"a name in a list of codes");
  // Saved values
  var v=new Values(Fresh());v.Set("KeyChange","daily");Same("daily",v.Text("keychange"),"Capitals");Refused(()=>v.Set("../evil","x"),"a name that leaves the folder");v.Delete("KEYCHANGE");Same("",v.Get("KeyChange"),"Deleted");
  // A profile can have spaces in its name, but not where a file name would lose them.
  v.Set("Max Privacy","{}");Same("Max Privacy",string.Join(",",v.Names()),"A name with a space");Must(v.Has("max privacy"),"It is not found again");
  foreach(var good in new[]{"Max Privacy","Max-privacy","a b c",new string('a',32)})Must(System.Text.RegularExpressions.Regex.IsMatch(good,Engine.ProfilePattern),"Not allowed: "+good);
  foreach(var bad in new[]{""," a","a ","a  b","a\tb","a\n","a.b","../a","a/b",new string('a',33)}){Must(!System.Text.RegularExpressions.Regex.IsMatch(bad,Engine.ProfilePattern),"Allowed: '"+bad+"'");if(bad.Length<33)Refused(()=>v.Set(bad,"{}"),"the name '"+bad+"'");}
  v.Delete("Max Privacy");
  // Updating from a version before 1.6.0: everything is taken over, and nothing that is newer is replaced
  var to=new Values(Fresh());var profiles=new Values(Fresh());to.Set("Theme","\"light\"");Import.Copy(new Dictionary<string,string>{{"Theme","\"dark\""},{"NetworkGuard","1"},{"Schedules","[{\"id\":\"a\"}]"},{"NextDnsProfile","abc123"},{"Hotkeys","{}"},{"LastProfile","\"Work\""},{"../x","1"},{"profiles/Work","{\"where\":\"Local\",\"dns\":{\"provider\":\"nextdns\",\"id\":\"abc123\"}}"},{"profiles/bad","no"},{"profiles/../x","{}"}},to,profiles);
  Same("Hotkeys,LastProfile,NetworkGuard,NextDnsProfile,Schedules,Theme",string.Join(",",to.Names()),"Taken over");Same("light",to.Text("Theme"),"A newer value stays");Same("Work",to.Text("LastProfile"),"The profile in use");Same("Work",string.Join(",",profiles.Names()),"Profiles");Same("abc123",profiles.Object("Work").O("dns").S("id"),"A profile's DNS");
  if(Os.Win){
   var ue=Make(new FakePlatform());WindowsUpgrade.Take(new Dictionary<string,string>{{"RelayPolicy","{\"only\":\"CZ,PL\",\"exclude\":\"\",\"strict\":true,\"exitCountry\":\"CH\"}"},{"KillSwitch","{\"on\":true,\"lan\":false}"},{"KeyChanged","5"},{"NextDnsServers","x"}},ue.Machine);
   Must(ue.SavedRules().Only=="CZ,PL" && ue.SavedRules().Strict && ue.KillWanted().On && !ue.KillWanted().Lan && !ue.Machine.Has("NextDnsServers"),"The PC's own state");WindowsUpgrade.Take(new Dictionary<string,string>{{"KeyChanged","1"}},ue.Machine);Same("5",ue.Machine.Text("KeyChanged"),"A newer state stays");
   var had=WindowsUpgrade.Dns(ue,Js.Object("{\"ver\":2,\"label\":\"Quad9\",\"name\":\"Quad9\",\"provider\":\"quad9\",\"id\":\"\",\"device\":\"\",\"servers\":[\"9.9.9.9\",\"149.112.112.112\"],\"template\":\"https://dns.quad9.net/dns-query\",\"relay\":\"\",\"over\":[],\"doh\":{\"ip\":\"9.9.9.9\",\"prev\":{\"template\":\"https://dns.quad9.net/dns-query\",\"auto\":false,\"fallback\":true}}}"));
   Must(had.S("provider")=="quad9" && had.S("tls")!="" && had.Rows("doh").Count==1 && had.Rows("doh")[0].O("prev").Is("fallback"),"The old DNS choice");
   Same("quad9,dnssb",string.Join(",",DnsChoice.From(WindowsUpgrade.Dns(ue,Js.Object("{\"provider\":\"spread\",\"name\":\"x\",\"relay\":\"spread\",\"over\":[\"quad9\",\"dnssb\"],\"servers\":\"127.0.0.54\"}"))).Over),"Spread over the same providers");
   Must(WindowsUpgrade.Dns(ue,Js.Object("{\"ver\":2,\"temp\":true}"))==null && WindowsUpgrade.Dns(ue,null)==null,"A paused filter is no choice");
  }
  Same("hello",Secret.Open(Secret.Close("hello")),"Account key");
  // Lists: a copy when the tunnel is stuck, but strict mode and the rules only take a live one
  var p=new FakePlatform();var e=Make(p);e.Catalog(Engine.Api+"/relays","relays");p.Pages[Engine.Api+"/relays"]=null;Same(4,Js.Rows(e.Catalog(Engine.Api+"/relays","relays")).Count,"The saved copy");Same(4,e.LiveServers().Count,"Read a moment ago");p.Seconds+=121;Refused(()=>e.LiveServers(),"a saved copy for the rules");
  p.Pages.Remove(Engine.Api+"/relays");e.ReadAhead(Engine.Api+"/relays");p.Seconds+=121;int steps=p.Steps;e.LiveServers();Same(steps+1,p.Steps,"A list read ahead long ago counts as a new one");e.ReadAhead(Engine.Api+"/relays");steps=p.Steps;e.ReadJson(Engine.Api+"/relays");Same(steps,p.Steps,"A list read ahead is not used");
  if(!Os.Win)return;
  // The kill switch as data, and the size of what Windows gets
  var rules=KillGate.Rules(true);Must(rules.Count<KillGate.MaxFilters && rules.Count(x=>x.Weight==0 && !x.Allow)==4 && KillGate.Rules(false).All(x=>x.Name!="local network"),"Kill switch rules");Same("200,40,72",KillGate.Sizes(),"Sizes");
  Must(Regex.IsMatch(DnsProxy.Arguments("127.0.0.54",5300,new[]{"9.9.9.9"},"quic","dns.quad9.net","dns.quad9.net","/dns-query"),"^-l 127.0.0.54 -p 5300 .* -u sdns://BA.* -f sdns://Ag"),"dnsproxy's arguments");Refused(()=>DnsProxy.Arguments("127.0.0.54",1,new[]{"9.9.9.9; calc"},"quic","a","b","/"),"an address with a command");
  var xml=System.Xml.Linq.XDocument.Parse(WindowsSetup.TaskXml("a & b","PC\\x",false,"c.exe","--headless \"d\"","PT20M",4));Must(xml.ToString().Contains("HighestAvailable") && xml.ToString().Contains("a &amp; b"),"Task");
 }
}
}
