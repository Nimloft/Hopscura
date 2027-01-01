using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Hopscura {
// New in 1.8.0: trusted networks, signing in to Wi-Fi, servers never to use, an exit for a site, schedules, the terminal, keys and updates.
static partial class Tests {
 static void TestTrusted(){
  Func<bool,Auto> at=on=>{var a=new Auto();if(on)a.E.User.Set("TrustedOff","1");a.E.User.Set("TrustedNetworks","[\"Home\"]");return a;};
  Func<Auto,string> sent=a=>string.Join(" ",a.Sent.Select(j=>j.S("action")+"/"+j.S("why")));
  var x=at(false);foreach(var n in new[]{"Cafe","Home"})x.A.Trust(n,OnX,"");Same("",sent(x),"Turned off, and it acted");
  // Joining, once. Opening Hopscura at home is not joining, and neither is connecting there by hand.
  x=at(true);x.A.Trust("Home",OnX,"");Same("",sent(x),"At the start");x.New();x.A.Trust("Home",OnX,"");Same("",sent(x),"Opened again at home");
  x.A.Trust("Cafe",OnX,"");x.A.Trust("",OnX,"");Same("",sent(x),"On another network, or none");
  x.Accept=false;x.A.Trust("Home",OnX,"");x.Accept=true;x.A.Trust("Home",OnX,"");x.A.Trust("Home",OnX,"");Same("disconnect/trusted",sent(x),"Joining a trusted network");Same("trusted",x.A.Told,"What it tells");
  x.New();x.Sent.Clear();x.A.Trust("",OnX,"");x.A.Trust("Home",OnX,"");Same("",sent(x),"A moment without a network");
  x.A.Trust("Cafe",OnX,"");x.New();x.A.Trust("Home",Trying,"");Same("disconnect/trusted",sent(x),"Obscura was still connecting, and Hopscura had been closed meanwhile");
  // A linked profile goes first. Names must match exactly.
  x=at(true);x.A.Trust("Cafe",OnX,"");x.A.Trust("Home",OnX,"Work");Same("",sent(x),"A linked profile");x.A.Trust("home",OnX,"");Same("",sent(x),"Another name");
  // A pause ends there, and the VPN stays off.
  x=at(true);x.A.Trust("Cafe",Off1,"");x.E.User.Set(Engine.PauseName,Js.Make(("until",x.P.Unix+60000),("minutes",5),("job",Js.Make(("action","connect")))));x.A.Trust("Home",Off1,"");Must(Paused(x.E)==null && x.Sent.Count==0,"The pause goes on");
  // The whole way: the helper takes the request, and the timeline has no name in it.
  var p=Known(new FakePlatform());var e=Make(p);Ask(e,"{\"action\":\"disconnect\",\"why\":\"trusted\",\"origin\":\"network\"}");
  string line=File.ReadLines(Path.Combine(e.Data,"events.ndjson")).Last();Must(p.Vpn=="disconnected" && Js.Object(line).S("why")=="trusted","The job: "+line);Same("desktop",Status(e).S("origin"),"The keys would take it for a drop");
 }
 static void TestSignIn(){
  // Before signing in there is often no connection yet. The pause still knows the way back.
  var p=Known(new FakePlatform{Vpn="connecting",Exit=null,Entry=null,Asked="old-exit"});var e=Make(p);e.Profiles.Set("Home",LocalOnly);e.User.Set("LastProfile","Home");Ask(e,"{\"action\":\"disconnect\",\"minutes\":10,\"signin\":true}");
  Must(p.Vpn=="disconnected" && Paused(e).Is("signin") && Paused(e).O("job").S("profile")=="Home","A pause to sign in: "+Js.Text(Status(e)));
  // It ends once the system saw the page go away, twice, and never because of what it said before.
  Func<string[],long> ends=says=>{
   var a=new Auto();long from=a.P.Unix;a.E.User.Set(Engine.PauseName,Js.Make(("until",from+600000),("minutes",10),("signin",true),("from",from),("job",Js.Make(("action","connect")))));
   foreach(var s in says){a.P.Seconds+=10;a.A.Look(s);}return (Automation.PausedUntil(a.E)-from)/1000;};
  foreach(var (says,at) in new[]{("full full full full",600L),("portal portal",600),("portal portal full",600),("portal portal full full",40),("limited limited full full",40),("portal full limited full full",50),("portal full full",30),(" ",600)})
   Same(at,ends(says.Split(' ')),"Ends after "+says);
  // An ordinary pause is not for signing in.
  var b=new Auto();b.E.User.Set(Engine.PauseName,Js.Make(("until",b.P.Unix+600000),("minutes",10),("job",Js.Make(("action","connect")))));foreach(var s in "portal portal full full full".Split(' ')){b.P.Seconds+=10;b.A.Look(s);}Same(b.P.Unix+550000,Automation.PausedUntil(b.E),"An ordinary pause");
  // On a network that is not trusted it does not connect into a wall, but not forever either.
  var c=new Auto();c.E.User.Set("NetworkGuard","1");c.A.Look("portal");c.A.Guard("Cafe",Off1,"",c.T);Same(0,c.Sent.Count,"Connected before signing in");c.A.Look("full");c.A.Guard("Cafe",Off1,"",c.T.AddMinutes(1));Same(1,c.Sent.Count,"Did not connect after signing in");
  c=new Auto();c.E.User.Set("NetworkGuard","1");c.A.Look("portal");c.A.Guard("Cafe",Off1,"",c.T);c.A.Guard("Cafe",Off1,"",c.T.AddMinutes(11));Same(1,c.Sent.Count,"Waits forever for a page");
  // What the app is told.
  foreach(var (net,vpn,want) in new[]{("portal","disconnected","yes"),("full","disconnected",""),("","disconnected",""),("limited","connecting","maybe"),("portal","connected","")}){
   var q=Known(new FakePlatform{Vpn=vpn,Net1=net});if(vpn!="connected"){q.Exit=null;q.Entry=null;}var w=Make(q);w.StatusFile=Path.Combine(w.Data,"state.json");w.HeartbeatFile=Path.Combine(w.Data,"heartbeat");var began=q.Now;
   w.KeepWatching=()=>{File.WriteAllText(w.HeartbeatFile,"");File.SetLastWriteTime(w.HeartbeatFile,q.Now);return (q.Now-began).TotalSeconds<60;};w.Monitor();Same(want,Status(w).S("signIn"),"The system says "+net+", Obscura "+vpn);
  }
 }
 static void Never1(Engine e,params string[] ids){e.User.Set("BlockedExits",Js.Of(ids.Select(i=>Js.Make(("id",i),("server",i))).ToList()));}
 static void TestNever(){
  var p=Known(new FakePlatform());var e=Make(p);Never1(e,"new-exit","Not an id!","../x");Same("new-exit",string.Join(",",e.Never()),"What is taken from the setting");
  for(int i=0;i<3;i++){p=Known(new FakePlatform());e=Make(p);Never1(e,"new-exit");Ask(e,"{\"action\":\"connect\",\"where\":\"International\",\"privacyMode\":true,\"countries\":\"FR\""+(i==1?",\"method\":\"test\"":i==2?",\"newExit\":true":"")+"}");Must(p.Exit.S("id")=="other-exit" && !p.Wanted.Contains("new-exit"),"Way "+i+" used it: "+string.Join(",",p.Wanted));}
  p=Known(new FakePlatform());e=Make(p);Never1(e,"new-exit","other-exit");Ask(e,"{\"action\":\"connect\",\"where\":\"International\",\"privacyMode\":true,\"countries\":\"FR\"}");
  Must(Status(e).S("stage")=="error" && Status(e).S("text").Contains("You chose never to use 2 servers") && p.Exit.S("id")=="old-exit","Nothing left: "+Status(e).S("text"));
  // Chosen: refused, with what to do. Going back to it: another one in the same country.
  p=Known(new FakePlatform());e=Make(p);Never1(e,"new-exit");Ask(e,"{\"action\":\"connectExit\",\"exit\":\"new-exit\"}");Must(Status(e).S("stage")=="error" && Status(e).S("text").Contains("Profiles") && p.Exit.S("id")=="old-exit","Chosen: "+Status(e).S("text"));
  foreach(var q in new[]{"\"ownRules\":true,\"why\":\"pause\"","\"back\":true"}){p=Known(new FakePlatform{Vpn="disconnected",Exit=null,Entry=null});e=Make(p);Never1(e,"new-exit");Ask(e,"{\"action\":\"connectExit\",\"exit\":\"new-exit\","+q+"}");Must(p.Vpn=="connected" && p.Exit.S("id")=="other-exit","Going back ("+q+"): "+Js.Text(Status(e)));}
  p=Known(new FakePlatform{Vpn="disconnected",Exit=null,Entry=null});e=Make(p);Never1(e,"new-exit","other-exit");Ask(e,"{\"action\":\"connectExit\",\"exit\":\"new-exit\",\"back\":true}");Must(Status(e).S("stage")=="error" && p.Vpn=="disconnected","Went to another country: "+Js.Text(Status(e)));
  p=Known(new FakePlatform{Vpn="disconnected",Exit=null,Entry=null});e=Make(p);Never1(e,"old-exit");Refused(()=>e.ConnectLast(),"the last exit, which is blocked");
 }
 static void TestSite(){
  const string host="shop.example.net";Func<FakePlatform,Engine> ask=p=>{var e=Make(p);e.Profiles.Set("Out","{\"where\":\"International\",\"countries\":\"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false}");e.User.Set("ActiveProfile","{\"exit\":\"old-exit\",\"profile\":\"Out\"}");Ask(e,"{\"action\":\"site\",\"host\":\""+host+"\"}");return e;};
  // It loads already: nothing moves.
  var p1=Known(new FakePlatform());var e1=ask(p1);Must(Status(e1).S("stage")=="connected" && Status(e1).Is("stayed") && p1.Wanted.Count==0,"It loaded already: "+Js.Text(Status(e1)));
  // The first that loads it is kept, also for a later reconnect.
  foreach(int no in new[]{403,429,451,503,0}){
   p1=Known(new FakePlatform{Code=x=>x=="other-exit"?200:no});e1=ask(p1);Must(p1.Exit.S("id")=="other-exit" && Status(e1).S("stage")=="connected" && Status(e1).Is("site") && !Status(e1).Is("stayed"),"With "+no+": "+Js.Text(Status(e1)));Same("other-exit",e1.User.Object("ActiveProfile").S("exit"),"Remembered");}
  foreach(int yes in new[]{200,301,404,401})Must(Engine.Loads(yes),yes+" is an answer");
  // None: back where it was. The name of the site is nowhere.
  p1=Known(new FakePlatform{Code=x=>403});e1=ask(p1);Must(p1.Exit.S("id")=="old-exit" && Status(e1).S("text").Contains("earlier connection is back"),"None loads it: "+Js.Text(Status(e1)));
  foreach(var f in Directory.GetFiles(e1.Data,"*",SearchOption.AllDirectories))if(Path.GetFileName(f)!="request.json")Must(!File.ReadAllText(f).Contains("shop."),"The site is in "+Path.GetFileName(f));
  // Whatever goes wrong: never left somewhere else without being told.
  int n=1;for(int at=0;at<=n;at++)foreach(var mode in new[]{"once","cancel"}){
   p1=Known(new FakePlatform{Code=x=>x=="other-exit"?200:403,Mode=at==0?"none":mode,At=at});var e=Make(p1);p1.Cancel=Path.Combine(e.Data,"cancel");p1.Steps=0;Ask(e,"{\"action\":\"site\",\"host\":\""+host+"\"}");p1.Settle();if(at==0){n=p1.Steps;continue;}
   var s=Status(e);string id=p1.Exit==null?"":p1.Exit.S("id");Must(s.S("stage")=="connected"?id==s.S("exit"):id=="old-exit" || s.S("text").Length>0 && p1.Vpn!="connected","Step "+at+" of "+n+" ("+p1.Kind+", "+mode+"): at "+id+", "+Js.Text(s));}
  // Without a connection, and names that are not a website.
  p1=Known(new FakePlatform{Vpn="disconnected",Exit=null,Entry=null});e1=ask(p1);Must(Status(e1).S("stage")=="error" && p1.Opened.Count==0,"Without a connection");
  foreach(var bad in new[]{"","localhost","router.local","10.0.0.1","nas","a..b","-a.com","a.com/x","a.com:80","http://a.com","printer.home.arpa","a b.com","é.com","[::1]"})Must(!Net.SiteName(bad),"Took "+bad);
  foreach(var ok in new[]{"example.org","www.bbc.co.uk","xn--bcher-kva.ch","a-b.io"})Must(Net.SiteName(ok),"Refused "+ok);
  var rows=new List<Ranked>();foreach(var x in "a1 DataPacket ams|a2 DataPacket ams|b1 M247 ams|a3 DataPacket fra|c1 xtom par|here M247 ams".Split('|')){var w=x.Split(' ');rows.Add(new Ranked{Exit=new Server{Id=w[0],Name=w[0],Host=w[1],City=w[2],Code="NL"}});}
  Same("a1,c1,b1,a3,a2",string.Join(",",Engine.Varied(rows,"here").Select(x=>x.Exit.Id).OrderBy(x=>x=="a1"?0:x=="c1"?1:x=="b1"?2:x=="a3"?3:4)),"All of them");var first=Engine.Varied(rows,"here",3).Select(x=>x.Exit.Host).ToList();Same(3,first.Distinct().Count(),"The first three are at different companies");
 }
 static void TestTimedOff(){
  foreach(var kind in new[]{"disconnect","pause"}){
   Func<string,(Auto,JsonObject)> at=minutes=>{var a=new Auto();var x=Js.Make(("id","a1"),("time","20:00"),("days","1111111"),("kind",kind));if(minutes!="")x["minutes"]=int.Parse(minutes);a.E.User.Set("Schedules",Js.Of(new List<JsonObject>{x}));return (a,x);};
   var (b,_)=at("45");b.A.Schedule(null,"",b.T);Same(0,b.Sent.Count,"Without an answer of Obscura");b.A.Schedule(OnX,"",b.T);b.A.Schedule(OnX,"",b.T.AddMinutes(1));
   Must(b.Sent.Count==1 && b.Sent[0].S("action")=="disconnect" && b.Sent[0].S("why")=="schedule" && b.Sent[0].L("minutes")==(kind=="pause"?45:0),kind+": "+string.Join(" ",b.Sent.Select(j=>Js.Text(j))));
   (b,_)=at("45");b.A.Schedule(Off1,"",b.T);b.A.Schedule(OnX,"",b.T.AddMinutes(2));Same(0,b.Sent.Count,kind+" when it was off already");
   (b,_)=at("45");b.A.Schedule(OnX,"",b.T.AddMinutes(11));Same(0,b.Sent.Count,kind+" that was missed");
  }
  foreach(var bad in new[]{0,-1,1441}){var a=new Auto();a.E.User.Set("Schedules","[{\"id\":\"a1\",\"time\":\"20:00\",\"days\":\"1111111\",\"kind\":\"pause\",\"minutes\":"+bad+"}]");a.A.Schedule(OnX,"",a.T);Same(0,a.Sent.Count,"A pause of "+bad);}
  // A scheduled disconnect also ends a pause, which would bring the VPN back.
  var c=new Auto();c.E.User.Set("Schedules","[{\"id\":\"a1\",\"time\":\"20:00\",\"days\":\"1111111\",\"kind\":\"disconnect\"}]");c.E.User.Set(Engine.PauseName,Js.Make(("until",c.P.Unix+60000),("minutes",5),("job",Js.Make(("action","connect")))));c.A.Schedule(Off1,"",c.T);Must(Paused(c.E)==null,"The pause goes on");
 }
 // docs/terminal.md: -Pause, -Resume and -City.
 static void TestTerminalPause(){
  var p=Known(new FakePlatform());var e=Make(p);e.Profiles.Set("Home",LocalOnly.Replace("Local","Countries").Replace("\"countries\":\"\"","\"countries\":\"DE\""));e.User.Set("ActiveProfile","{\"exit\":\"old-exit\",\"profile\":\"Home\"}");string said=Command(e,("Pause","15"));
  Must(p.Vpn=="disconnected" && Paused(e).L("minutes")==15 && said.Contains("-Resume"),"-Pause 15: "+said);Must(Command(e,("Pause","15")).Contains("Connect first"),"Paused twice");
  File.WriteAllText(Path.Combine(e.Data,"state.json"),"{\"time\":"+p.Unix+"}");Must(e.Watched(),"The app is open");
  said=Command(e,("Resume","1"));Must(p.Vpn=="connected" && p.Exit.S("country_code")=="de" && Paused(e)==null && e.User.Object("ActiveProfile").S("profile")=="Home","-Resume: "+said);
  Must(Command(e,("Resume","1")).Contains("not paused"),"-Resume without a pause");foreach(var bad in new[]{"0","1441","x","1.5",""})Must(Command(e,("Pause",bad)).Contains("ERROR") && p.Vpn=="connected","-Pause "+bad);
  // A pause of long ago that could not end.
  Command(e,("Pause","1"));p.Seconds+=3600;said=Command(e,("Resume","1"));Must(p.Vpn=="connected","-Resume an hour later: "+said);
  Func<FakePlatform> towns=()=>{var q=Known(new FakePlatform());var all=new[]{("nl-ams-1","nl","ams","Amsterdam"),("nl-rtm-1","nl","rtm","Rotterdam"),("gb-bir-1","gb","bir","Birmingham"),("us-bir-1","us","bir","Birmingham, AL"),("us-was-1","us","was","Washington, DC")};
   Lists(q,FakePlatform.Entries,all.Select(x=>Js.Make(("id",x.Item1),("provider_id",x.Item1),("country_code",x.Item2),("city_code",x.Item3),("city_name",x.Item4))).ToArray(),Mull(all.Select((x,i)=>M(x.Item1,"9.9.9."+(i+1))).ToArray()));return q;};
  foreach(var (typed,want) in new[]{("Amsterdam","nl-ams"),("nl-rtm","nl-rtm"),("amsterdam, Rotterdam","nl-ams,nl-rtm"),("Washington, DC","us-was"),("washington","us-was"),("Birmingham, AL","us-bir"),("gb-bir","gb-bir"),("Birmingham","gb-bir")})Same(want,string.Join(",",Make(towns()).CityCodes(typed)),"-City "+typed);
  foreach(var bad in new[]{"Atlantis","Amsterdam,Atlantis",","," "})Refused(()=>Make(towns()).CityCodes(bad),"-City "+bad);
  p=towns();said=Command(Make(p),("City","Rotterdam"),("PrivacyMode","1"),("CountryCode","NL"));Same("nl-rtm-1",p.Wanted.LastOrDefault(),"-City Rotterdam: "+said);
  p=towns();said=Command(Make(p),("City","Rotterdam"),("ProfileName","Home"),("CountryCode","NL"));Must(p.Wanted.Count==0 && said.Contains("cannot be used with -ProfileName"),"-City with a profile: "+said);
 }
 static void TestKeyring(){
  var (read,write,drop)=(Keyring.Reads,Keyring.Writes,Keyring.Drops);var ring=new Dictionary<string,string>();string moved;
  try{
   // None, or one that refuses or forgets: as before.
   foreach(var bad in new Func<string,string,bool>[]{(n,k)=>false,(n,k)=>true}){Keyring.Writes=bad;Keyring.Reads=n=>"";string kept=Keyring.Close("K","abc");Must(!Keyring.Holds(kept) && Secret.Open(kept)=="abc","Lost the key");Same("abc",Keyring.Open("K",kept,out moved),"Reading it back");Same(null,moved,"Says it moved");}
   Keyring.Writes=(n,k)=>{ring[n]=k;return true;};Keyring.Reads=n=>ring.TryGetValue(n,out var v)?v:"";Keyring.Drops=n=>ring.Remove(n);
   string mark=Keyring.Close("K","abc");Must(mark=="keyring" && Keyring.Open("K",mark,out moved)=="abc" && moved==null && Keyring.Open("Other",mark,out moved)=="","In the keyring");
   Keyring.Forget("K",Secret.Close("x"));Same(1,ring.Count,"Removed a key that is not in use");Keyring.Forget("K",mark);Same(0,ring.Count,"Left the key behind");
   // One from an earlier version moves, except on Windows, which encrypts it already.
   Same("old",Keyring.Open("K",Secret.Close("old"),out moved),"The earlier key");Same(Os.Win?null:"keyring",moved,"Where it goes");Same("",Keyring.Open("K","",out moved),"No key");
  }finally{Keyring.Reads=read;Keyring.Writes=write;Keyring.Drops=drop;}
  if(Os.Win)Must(!Keyring.Writes("x","y") && Keyring.Reads("x")=="","Windows has no such keyring");
 }
 static void TestRelease(){
  string hash=new string('a',64);Func<string,string,string,long,string,string> json=(tag,name,url,size,digest)=>"{\"tag_name\":\""+tag+"\",\"assets\":[{\"name\":\"other.zip\"},{\"name\":\""+name+"\",\"size\":"+size+",\"digest\":"+digest+",\"browser_download_url\":\""+url+"\"}]}";
  string at="https://github.com/Nimloft/Hopscura/releases/download/v1.9.0/",win="Hopscura-1.9.0-Windows-x64.zip",lin="Hopscura-1.9.0-Linux-x64.tar.gz",good="\"sha256:"+hash+"\"";var now=new Version(1,8,0,0);
  foreach(bool w in new[]{true,false}){string n=w?win:lin;var r=Release.Of(json("v1.9.0",n,at+n,5,good),now,w);Must(r.Complete && r.Version=="1.9.0" && r.Url==at+n && r.Hash==hash && r.Size==5,"A good one");Must(!Release.Of(json("v1.9.0",w?lin:win,at+n,5,good),now,w).Complete,"The file of the other system");}
  // Without a checksum, or from elsewhere, there is a newer version, but nothing to download here.
  foreach(var bad in new[]{json("v1.9.0",win,at+win,5,"null"),json("v1.9.0",win,at+win,5,"\"md5:1\""),json("v1.9.0",win,at+win,5,"\"sha256:xyz\""),json("v1.9.0",win,"https://evil.example/"+win,5,good),json("v1.9.0",win,at.Replace("https","http")+win,5,good),json("v1.9.0",win,at+win,0,good),json("v1.9.0",win,at+win,900000000,good),"{\"tag_name\":\"v1.9.0\"}"})Must(!Release.Of(bad,now,true).Complete,"Would download "+bad);
  foreach(var none in new[]{json("v1.8.0",win,at+win,5,good),json("v1.7.9",win,at+win,5,good),json("../../1.9.0",win,at+win,5,good),"{}","","[]","x"})Must(Release.Of(none,now,true)==null,"Newer: "+none);
  // The download itself, from a server of our own.
  var body=new byte[300000];new Random(1).NextBytes(body);string sum=Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();var server=new TcpListener(IPAddress.Loopback,0);server.Start();int asked=0;Func<byte[]> gives=()=>body;string head="200 OK";
  Task.Run(()=>{try{while(true)using(var c=server.AcceptTcpClient()){asked++;var s=c.GetStream();s.ReadAtLeast(new byte[2000],1);var b=gives();s.Write(Encoding.ASCII.GetBytes("HTTP/1.1 "+head+"\r\nContent-Length: "+b.Length+"\r\nConnection: close\r\n\r\n"));s.Write(b);s.Flush();c.Client.Shutdown(SocketShutdown.Send);Thread.Sleep(50);}}catch(Exception){}});
  try{
   string folder=Fresh();var r=new Release{Version="1.9.0",File=win,Url="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/x",Hash=sum,Size=body.Length};int seen=-1;Func<string> files=()=>string.Join(",",Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(x=>x));
   string got=r.Get(folder,x=>seen=x,default);Must(File.ReadAllBytes(got).SequenceEqual(body) && seen==100 && files()==win,"A download: "+files()+" "+seen);
   if(Os.Win)Must(File.ReadAllText(got+":Zone.Identifier").Contains("ZoneId=3"),"Windows is not told where it came from");
   Same(got,r.Get(folder,x=>{},default),"Again");Same(1,asked,"Downloaded the same file twice");
   // Another file with that name is not touched.
   File.WriteAllText(got,"mine");string second=r.Get(folder,x=>{},default);Must(File.ReadAllText(got)=="mine" && second!=got && File.ReadAllBytes(second).SequenceEqual(body),"Somebody's file: "+files());
   folder=Fresh();var changed=(byte[])body.Clone();changed[7]^=1;foreach(var wrong in new[]{changed,body.Take(1000).ToArray(),body.Concat(body).ToArray()}){gives=()=>wrong;Must(Refused(()=>r.Get(folder,x=>{},default),"a damaged download").Contains("deleted") && files()=="","Kept a damaged file: "+files());}
   gives=()=>body;head="404 Not Found";Must(Refused(()=>r.Get(folder,x=>{},default),"an error").Contains("404") && files()=="","An error");head="200 OK";
   var stop=new CancellationTokenSource();bool cancelled=false;try{r.Get(folder,x=>stop.Cancel(),stop.Token);}catch(OperationCanceledException){cancelled=true;}Must(cancelled && files()=="","Stopped: "+files());
  }finally{server.Stop();}
 }
}
}
