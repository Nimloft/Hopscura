using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Hopscura {
// New in 1.8.0: pausing the VPN, choosing a city, and moving away from a slow exit.
static partial class Tests {
 static void Ask(Engine e,string q){File.WriteAllText(Path.Combine(e.Data,"request.json"),q);Job.Run(e);}
 static JsonObject Paused(Engine e){return e.User.Object(Engine.PauseName);}
 static void TestPause(){
  // It disconnects, and keeps how to get back: the profile, or without one the same exit with its own rules.
  foreach(bool named in new[]{true,false}){
   var p=Known(new FakePlatform());var e=Make(p);e.Profiles.Set("Home",LocalOnly.Replace("Local","Countries").Replace("\"countries\":\"\"","\"countries\":\"DE\""));e.User.Set("ActiveProfile",Js.Make(("exit","old-exit"),("profile",named?"Home":""),("hosts",named?"":"M247")));
   e.KillSwitch("on",true);Ask(e,"{\"action\":\"disconnect\",\"minutes\":15,\"origin\":\"desktop\"}");var x=Paused(e);
   Must(p.Vpn=="disconnected" && Status(e).S("stage")=="disconnected" && Status(e).L("minutes")==15 && p.Filters==0,"Pausing: "+Js.Text(Status(e)));
   Must(x!=null && Math.Abs(x.L("until")-p.Unix-900000)<30000,"The end of the pause: "+(x==null?"none":Js.Text(x)));var job=x.O("job");
   Must(named?job.S("action")=="connect" && job.S("profile")=="Home":job.S("action")=="connectExit" && job.S("exit")=="old-exit" && job.S("excludeHosts")=="M247" && job.Is("ownRules"),"The way back: "+Js.Text(job));
   var line=Js.Object(File.ReadLines(Path.Combine(e.Data,"events.ndjson")).Last());Must(line.S("k")=="disconnected" && line.L("minutes")==15,"The timeline: "+Js.Text(line));
   // What is kept works as a request.
   Ask(e,Js.Text(job));Must(Status(e).S("stage")=="connected" && p.Exit.S("country_code")=="de" && Paused(e)==null,"Connecting again: "+Js.Text(Status(e)));
   line=Js.Object(File.ReadLines(Path.Combine(e.Data,"events.ndjson")).Last());Same("pause",line.S("why"),"Why it connected");
  }
  foreach(var bad in new[]{"0","-5","1441","99999","1.5","\"5 \"","\"x\""}){var p=Known(new FakePlatform());var e=Make(p);Ask(e,"{\"action\":\"disconnect\",\"minutes\":"+bad+"}");Must(p.Vpn=="connected" && Status(e).S("stage")=="error" && Paused(e)==null,"A pause of "+bad+" minutes: "+Js.Text(Status(e)));}
  {var p=Known(new FakePlatform{Vpn="disconnected",Exit=null,Entry=null});var e=Make(p);Ask(e,"{\"action\":\"disconnect\",\"minutes\":5}");Must(Status(e).S("stage")=="error" && Paused(e)==null,"Paused a VPN that was off");}
  // Disconnecting for good ends a pause, and so does every connection.
  foreach(var q in new[]{"{\"action\":\"disconnect\"}","{\"action\":\"connectExit\",\"exit\":\"new-exit\"}"}){var p=Known(new FakePlatform());var e=Make(p);Ask(e,"{\"action\":\"disconnect\",\"minutes\":5}");Must(Paused(e)!=null,"No pause");Ask(e,q);Must(Paused(e)==null,"Still paused after "+q);}
  // Whatever goes wrong: never connected and paused, and never off without the way back.
  int n=1;for(int at=0;at<=n;at++)foreach(var mode in new[]{"once","lasting"}){
   var p=Known(new FakePlatform());var e=Make(p);p.Steps=0;p.At=at;p.Mode=at==0?"none":mode;Ask(e,"{\"action\":\"disconnect\",\"minutes\":5}");if(at==0){n=p.Steps;continue;}p.Mode="none";p.Settle();
   Must((Paused(e)!=null)==(p.Vpn=="disconnected") || Status(e).S("stage")=="error" && p.Vpn=="disconnected","Step "+at+" of "+n+" ("+p.Kind+", "+mode+"): "+p.Vpn+" and "+(Paused(e)==null?"not ":"")+"paused. "+Js.Text(Status(e)));
  }
 }
 static void TestPauseEnds(){
  Func<int,Auto> at=minutes=>{var a=new Auto();a.E.Profiles.Set("Home",LocalOnly);a.E.User.Set(Engine.PauseName,Js.Make(("until",a.P.Unix+60000L*minutes),("minutes",minutes),("job",Automation.Connect("Home","pause"))));return a;};
  var x=at(5);x.A.Resume(Off1,"");Must(x.Sent.Count==0 && Automation.PausedUntil(x.E)==x.P.Unix+300000,"Connected during the pause");
  x.P.Seconds+=301;x.A.Resume(Trying,"");Same(0,x.Sent.Count,"Got in the way of Obscura");x.Accept=false;x.A.Resume(Off1,"");x.Accept=true;x.A.Resume(Off1,"");
  Must(x.Sent.Count==1 && x.Sent[0].S("profile")=="Home" && x.Sent[0].S("why")=="pause","After the pause: "+string.Join(" ",x.Sent.Select(j=>Js.Text(j))));
  // Failed: again after longer and longer, ten times in all, also when the app was opened again meanwhile.
  x.End("error");x.A.Resume(Off1,"");Same(1,x.Sent.Count,"Tried again at once");x.P.Seconds+=31;x.New();x.A.Resume(Off1,"");Same(2,x.Sent.Count,"Did not try again");
  for(int i=0;i<30;i++){x.P.Seconds+=301;x.A.Resume(Off1,"");x.End("error");}Must(x.Sent.Count==10 && Automation.PausedUntil(x.E)==0 && !Paused(x.E).Has("job") && x.A.PauseFailed && x.A.Note.Contains("not protected"),"Tries: "+x.Sent.Count+", "+x.A.Note);
  // Connected, cancelled by the person, or long ago.
  x=at(5);x.A.Resume(OnX,"");Must(Paused(x.E)==null,"Connected, and still paused");
  x=at(5);x.P.Seconds+=301;x.A.Resume(Off1,"");x.P.Seconds+=5;x.End("cancelled");x.P.Seconds+=600;x.A.Resume(Off1,"");Must(x.Sent.Count==1 && Paused(x.E)==null,"Connected again after it was cancelled");
  x=at(5);x.P.Seconds+=90000;x.A.Resume(Off1,"");Must(x.Sent.Count==0 && Paused(x.E)==null,"Connected a day later");
  x=at(5);x.P.Seconds+=301;x.A.Resume(null,"");Same(0,x.Sent.Count,"Obscura did not answer");x.A.Resume(null,"stopped");Same(1,x.Sent.Count,"Its service had stopped");
  // The profile was renamed, or deleted.
  x=at(1);x.P.Seconds+=61;x.E.Profiles.Delete("Home");x.E.Profiles.Set("Flat",LocalOnly);x.E.User.Set("Renamed","[{\"from\":\"Home\",\"to\":\"Flat\"}]");x.A.Resume(Off1,"");Same("Flat",x.Sent[0].S("profile"),"Renamed");
  x=at(1);x.P.Seconds+=61;x.E.Profiles.Delete("Home");x.A.Resume(Off1,"");Must(x.Sent.Count==1 && !x.Sent[0].Has("profile"),"Deleted");
  // Any program can write the setting. It can only connect.
  foreach(var bad in new[]{"{\"until\":1}","[]","x","{\"until\":"+x.P.Unix+",\"job\":{\"action\":\"killswitch\",\"mode\":\"off\"}}","{\"until\":99999999999999,\"job\":{\"action\":\"connect\"}}"}){x=new Auto();x.E.User.Set(Engine.PauseName,bad);x.A.Resume(Off1,"");Must(x.Sent.Count==0 && Automation.PausedUntil(x.E)==0,"Took "+bad);}
  // A network that is not trusted: opening the app again does not end the pause, joining another one does.
  x=at(30);x.E.User.Set("NetworkGuard","1");x.A.Guard("Cafe",Off1,"",x.T);Same(0,x.Sent.Count,"Opening Hopscura ended the pause");x.A.Guard("Hotel",Off1,"",x.T);Same(1,x.Sent.Count,"Not protected on a new network");
  x=at(30);x.E.User.Set("NetworkGuard","1");x.E.User.Set("TrustedNetworks","[\"Home\"]");x.A.Guard("Home",Off1,"",x.T);x.A.Guard("Cafe",Off1,"",x.T);Same(1,x.Sent.Count,"Not protected after leaving a trusted network");
 }
 // The whole way: the monitor shows the end and connects, and a linked network does not end a pause when the app is opened again.
 static void TestPauseWatched(){
  var p=Known(new FakePlatform{Vpn="disconnected",Exit=null,Entry=null,Network="Work"});var e=Make(p);e.Profiles.Set("EU",LocalOnly);e.User.Set("Networks","[{\"network\":\"Work\",\"profile\":\"EU\"}]");
  e.User.Set(Engine.PauseName,Js.Make(("until",p.Unix+120000),("minutes",2),("job",Automation.Connect("EU","pause"))));
  e.StatusFile=Path.Combine(e.Data,"state.json");e.HeartbeatFile=Path.Combine(e.Data,"heartbeat");var began=p.Now;double seen=-1;JsonObject job=null;string shown="";
  e.KeepWatching=()=>{File.WriteAllText(e.HeartbeatFile,"");File.SetLastWriteTime(e.HeartbeatFile,p.Now);string f=Path.Combine(e.Data,"request.json");if(shown=="" && File.Exists(e.StatusFile))shown=Status(e).S("pausedUntil");if(File.Exists(f)){job=Js.Object(File.ReadAllText(f));seen=(p.Now-began).TotalSeconds;return false;}return (p.Now-began).TotalSeconds<200;};
  e.Monitor();Must(shown!="" && shown!="0","The monitor does not say when it ends");Must(job.S("why")=="pause" && seen>=120 && seen<130,"Connected after "+seen+" s: "+(job==null?"not at all":Js.Text(job)));
 }
 static void TestCity(){
  Func<FakePlatform> at=()=>{var p=Known(new FakePlatform());var all=new[]{("nl-ams-1","nl","ams","Amsterdam"),("nl-ams-2","nl","ams","Amsterdam"),("nl-ams-3","nl","ams","Amsterdam"),("nl-rtm-1","nl","rtm","Rotterdam"),("de-fra-1","de","fra","Frankfurt"),("fr-par-1","fr","par","Paris")};
   Lists(p,FakePlatform.Entries,all.Select(x=>Js.Make(("id",x.Item1),("provider_id",x.Item1),("country_code",x.Item2),("city_code",x.Item3),("city_name",x.Item4))).ToArray(),Mull(all.Select((x,i)=>M(x.Item1,"9.9.9."+(i+1))).ToArray()));return p;};
  Func<string,string,(FakePlatform,Engine)> go=(more,profile)=>{var p=at();var e=Make(p);if(profile!="")e.Profiles.Set("Trip",profile);Ask(e,"{\"action\":\"connect\",\"where\":\"International\",\"privacyMode\":true"+more+"}");return (p,e);};
  for(int i=0;i<2;i++){
   foreach(var (cities,countries,fits) in new[]{("nl-rtm","","nl-rtm-1"),("nl-ams","","nl-ams-1 nl-ams-2 nl-ams-3"),("nl-rtm,fr-par","","nl-rtm-1 fr-par-1"),("nl-rtm","DE","nl-rtm-1 de-fra-1")}){
    var (p,e)=i==0?go(",\"cities\":\""+cities+"\",\"countries\":\""+countries+"\"",""):go(",\"profile\":\"Trip\"","{\"where\":\"Countries\",\"countries\":\""+countries+"\",\"cities\":\""+cities+"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false}");
    Must(Status(e).S("stage")=="connected" && fits.Split(' ').Contains(p.Exit.S("id")),(i==0?"Asked for ":"A profile for ")+cities+" "+countries+" gave "+Js.Text(Status(e)));
    Same(i==0,e.User.Object("ActiveProfile").Is("chosen"),"A place chosen without a profile");
   }}
  // The next ones get their turn, all in the same city.
  {var p=at();p.Silent=new List<string>{"nl-ams-1","nl-ams-2"};var e=Make(p);Ask(e,"{\"action\":\"connect\",\"where\":\"International\",\"privacyMode\":true,\"cities\":\"nl-ams\"}");Must(p.Exit.S("id")=="nl-ams-3" && p.Wanted.All(x=>x.StartsWith("nl-ams")),"Two silent servers in one city: "+string.Join(",",p.Wanted));}
  {var (p,e)=go(",\"cities\":\"se-sto\"","");Must(p.Wanted.Count==0 && Status(e).S("text").Contains("no Mullvad exits in se-sto"),"A city without servers: "+Js.Text(Status(e)));}
  foreach(var bad in new[]{"NL-AMS","nl","nl-ams;x","../x","nl-ams\\n","nl-amsterdamned"}){var (p,e)=go(",\"cities\":\""+bad+"\"","");Must(p.Wanted.Count==0 && Status(e).S("stage")=="error","Took the city "+bad+": "+Js.Text(Status(e)));}
  // The dial lists by the profile, and choosing keeps to it.
  {var p=at();var e=Make(p);e.Profiles.Set("Trip","{\"where\":\"Countries\",\"countries\":\"\",\"cities\":\"nl-rtm\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false}");
   Ask(e,"{\"action\":\"connectExit\",\"exit\":\"nl-rtm-1\",\"profile\":\"Trip\"}");Same("connected",Status(e).S("stage"),"A server in the city");Ask(e,"{\"action\":\"connectExit\",\"exit\":\"nl-ams-1\",\"profile\":\"Trip\"}");Must(Status(e).S("stage")=="error" && p.Exit.S("id")=="nl-rtm-1","A server outside the city");}
 }
 static void TestSlowSwitch(){
  var slow=new Health{State="slow",Reason="latency",Ready=true};var loss=new Health{State="slow",Reason="loss",Ready=true};var ok=new Health{Ready=true};
  var a=new Auto();var t=a.T;var u=a.E.User;a.E.Profiles.Set("Home",LocalOnly);u.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Home\"}");
  Action<Health,double?,double,double> go=(q,bits,from,to)=>{for(double s=from;s<=to;s+=3)a.A.Slow(OnX,q,bits,t.AddSeconds(s));};
  go(loss,0,0,300);Same(0,a.Sent.Count,"Moved while turned off");u.Set("SlowSwitch","1");
  a.New();go(ok,0,0,30);go(slow,0,33,80);Same(0,a.Sent.Count,"Moved within a minute");go(slow,0,83,120);Must(a.Sent.Count==1 && a.Sent[0].S("profile")=="Home" && a.Sent[0].Is("newExit") && a.Sent[0].S("why")=="slow","Did not move: "+a.Sent.Count);
  go(slow,0,123,600);Same(1,a.Sent.Count,"Moved twice within ten minutes");go(slow,0,603,800);Same(2,a.Sent.Count,"Did not move again");go(slow,0,803,1700);Same(2,a.Sent.Count,"Moving did not help, and it went on every ten minutes");
  a.Clear();go(ok,0,0,0);go(slow,5e6,3,600);Same(0,a.Sent.Count,"Interrupted a download that made it slow itself");a.Clear();go(ok,0,0,0);go(loss,5e6,3,70);Same(1,a.Sent.Count,"Waited while data was lost");
  a.Clear();go(ok,0,0,0);go(slow,0,3,40);go(ok,0,43,43);go(slow,0,46,90);Same(0,a.Sent.Count,"It was fine in between");
  a.Clear();a.A.App="game.exe";go(ok,0,0,0);go(loss,0,3,300);Same(0,a.Sent.Count,"Interrupted a program with its own profile");
  // A favourite, a city, or a connection made elsewhere: another server in the same city.
  foreach(var made in new[]{"{\"exit\":\"x1\",\"profile\":\"\",\"chosen\":true}","{\"exit\":\"x2\",\"profile\":\"Home\"}"}){u.Set("ActiveProfile",made);a.Clear();go(ok,0,0,0);go(loss,0,3,70);Must(a.Sent.Count==1 && a.Sent[0].Is("sameCity") && !a.Sent[0].Has("newExit") && a.Sent[0].S("profile")=="","Left the place that was chosen: "+Js.Text(a.Sent[0]));}
  u.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"\"}");a.Clear();go(ok,0,0,0);go(loss,0,3,70);Must(a.Sent[0].Is("newExit"),"Connected without choosing a place");
  // The whole way: a favourite stays one through a move in its city and a new entry server.
  var p=Known(new FakePlatform());var e=Make(p);Ask(e,"{\"action\":\"connectExit\",\"exit\":\"new-exit\"}");Must(e.ChosenPlace(e.State()),"A favourite is not a chosen place");
  Ask(e,"{\"action\":\"connect\",\"where\":\"International\",\"privacyMode\":true,\"sameCity\":true}");Must(p.Exit.S("id")=="other-exit" && e.ChosenPlace(e.State()),"After a move in the same city: "+Js.Text(Status(e)));Ask(e,"{\"action\":\"entry\"}");Must(Status(e).Is("entry") && e.ChosenPlace(e.State()),"After a new entry server: "+Js.Text(Status(e)));
  // And through the monitor.
  p=Known(new FakePlatform());e=Make(p);e.User.Set("SlowSwitch","1");e.StatusFile=Path.Combine(e.Data,"state.json");e.HeartbeatFile=Path.Combine(e.Data,"heartbeat");var began=p.Now;JsonObject job=null;
  e.KeepWatching=()=>{File.WriteAllText(e.HeartbeatFile,"");File.SetLastWriteTime(e.HeartbeatFile,p.Now);if((p.Now-began).TotalMinutes>4)p.Site=x=>null;string f=Path.Combine(e.Data,"request.json");if(File.Exists(f))job=Js.Object(File.ReadAllText(f));return job==null && (p.Now-began).TotalMinutes<12;};
  e.Monitor();Must(job!=null && job.S("why")=="slow","The monitor did not move");
 }
}
}
