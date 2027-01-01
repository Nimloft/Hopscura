using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
// What can happen during a pause, and when it ends. Each of these went wrong in 1.8.0 before it was released.
namespace Hopscura {
static partial class Tests {
 static Engine Same1(FakePlatform p,Engine e){string f=Path.GetDirectoryName(e.Data);return new Engine(p,Path.Combine(f,"data"),Path.Combine(f,"settings"),Path.Combine(f,"machine"));}
 static void Watch1(FakePlatform q,Engine w,int seconds,Action each=null){w.StatusFile=Path.Combine(w.Data,"state.json");w.HeartbeatFile=Path.Combine(w.Data,"heartbeat");var began=q.Now;w.KeepWatching=()=>{if(each!=null)each();File.WriteAllText(w.HeartbeatFile,"");File.SetLastWriteTime(w.HeartbeatFile,q.Now);return (q.Now-began).TotalSeconds<seconds;};w.Monitor();}
 // -Pause in the terminal, just after the monitor saw that the VPN is on.
 static void TestPauseRace(){
  var p=Known(new FakePlatform());var e=Make(p);string said="";bool done=false;
  p.Counted=()=>{if(done || p.Seconds<5)return;done=true;File.WriteAllText(Path.Combine(e.Data,"state.json"),"{\"time\":"+p.Unix+"}");said=Command(Same1(p,e),("Pause","15"));p.Settle();};
  Watch1(p,e,60);Must(done && said.Contains("connects again"),"never paused: "+said);Must(Paused(e)!=null,"The monitor threw the pause away. VPN "+p.Vpn+". The terminal said: "+said.Trim());
 }
 static void TestPauseSilentTold(){
  var a=new Auto();a.E.User.Set(Engine.PauseName,Js.Make(("until",a.P.Unix+60000),("minutes",1),("job",Automation.Connect("","pause"))));a.P.Seconds+=61;a.A.Resume(Off1,"");Same(1,a.Sent.Count,"first try");a.End("error");
  for(int i=0;i<1200;i++){a.P.Seconds+=3;a.A.Resume(Trying,"");}Must(a.Sent.Count>1 || a.A.PauseFailed,"An hour later Obscura still says connecting: no second try, and nobody is told");
 }
 static void TestPauseProgramClosed(){
  var a=new Auto();var home=LocalOnly;a.E.Profiles.Set("Home",home);a.E.Profiles.Set("Work",home);a.E.User.Set("AppProfiles","[{\"app\":\"game.exe\",\"profile\":\"Work\",\"auto\":true}]");string app=Os.Win?"game":"game.exe";
  Action<ObscuraState,int> go=(s,n)=>{for(int i=0;i<n;i++){a.T=a.T.AddSeconds(1);a.A.Programs(s,0,a.T);}};
  a.E.User.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Home\"}");go(OnX,10);a.P.Running=new List<string>{app};go(OnX,20);Same("Work",a.Sent.Last().S("profile"),"Opening");
  a.E.User.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Work\"}");go(OnX,5);
  a.E.User.Set(Engine.PauseName,Js.Make(("until",a.P.Unix+600000),("minutes",10),("job",Automation.Connect("Work","pause"))));go(Off1,5);a.P.Running.Clear();go(Off1,20);
  a.E.User.Delete(Engine.PauseName);go(OnX,30);Same("Home",a.Sent.Last().S("profile"),"Closed during the pause: after the pause it stays with");
 }
 static void TestPauseProgramOpened(){
  var a=new Auto();a.E.Profiles.Set("Home",LocalOnly);a.E.Profiles.Set("Work",LocalOnly);a.E.User.Set("AppProfiles","[{\"app\":\"game.exe\",\"profile\":\"Work\",\"auto\":true}]");string app=Os.Win?"game":"game.exe";
  Action<ObscuraState,int> go=(s,n)=>{for(int i=0;i<n;i++){a.T=a.T.AddSeconds(1);a.A.Programs(s,0,a.T);}};
  a.E.User.Set("ActiveProfile","{\"exit\":\"x1\",\"profile\":\"Home\"}");go(OnX,10);a.E.User.Set(Engine.PauseName,Js.Make(("until",a.P.Unix+600000),("minutes",10),("job",Automation.Connect("Home","pause"))));
  go(Off1,5);a.P.Running=new List<string>{app};go(Off1,10);a.E.User.Delete(Engine.PauseName);go(OnX,30);Same(1,a.Sent.Count,"Opened during the pause, still open after it. Switches");
 }
 static void TestPauseFailedStays(){
  var a=new Auto();a.E.User.Set(Engine.PauseName,Js.Make(("until",a.P.Unix-1000),("minutes",1),("tries",10),("job",Automation.Connect("","pause"))));a.A.Resume(Off1,"");Must(a.A.PauseFailed,"control: not failed");
  a.E.Disconnect();a.A.Resume(Off1,"");Must(!a.A.PauseFailed,"Chose Disconnect after ten failed tries: still reported as a failed pause");
 }
 static void TestNeverOnly(){
  var p=Known(new FakePlatform());var all=new[]{("nl-ams-1","nl","ams","Amsterdam"),("de-fra-1","de","fra","Frankfurt"),("fr-par-1","fr","par","Paris")};
  Lists(p,FakePlatform.Entries,all.Select(x=>Js.Make(("id",x.Item1),("provider_id",x.Item1),("country_code",x.Item2),("city_code",x.Item3),("city_name",x.Item4))).ToArray(),Mull(all.Select((x,i)=>M(x.Item1,"9.9.9."+(i+1))).ToArray()));
  var e=Make(p);Ask(e,"{\"action\":\"connect\",\"where\":\"International\",\"privacyMode\":true,\"cities\":\"nl-ams\"}");Same("nl-ams-1",p.Exit.S("id"),"control");Must(e.User.Object("ActiveProfile").Is("chosen"),"control: chosen");p.Settle();
  Never1(e,"nl-ams-1");Ask(e,"{\"action\":\"connect\",\"where\":\"International\",\"privacyMode\":true,\"sameCity\":true}");Must(p.Exit.S("id")=="nl-ams-1" && Status(e).S("text").StartsWith("No other server"),"Other server in the same city left it");p.Settle();
  Ask(e,"{\"action\":\"connect\",\"where\":\"International\",\"privacyMode\":true,\"sameCity\":true,\"leave\":true}");Must(Status(e).S("stage")=="connected" && p.Exit.S("id")!="nl-ams-1","Still on the server that is never used: "+Status(e).S("text"));
 }
 static void TestPauseBlip(){
  var a=new Auto();a.E.User.Set("NetworkGuard","1");a.A.Guard("Cafe",OnX,"",a.T);a.E.User.Set(Engine.PauseName,Js.Make(("until",a.P.Unix+3600000),("minutes",60),("job",Automation.Connect("","pause"))));
  a.A.Guard("Cafe",Off1,"",a.T);Same(0,a.Sent.Count,"control");a.A.Guard("",Off1,"",a.T);a.A.Guard("Cafe",Off1,"",a.T.AddSeconds(10));Same(0,a.Sent.Count,"The same network after a moment without it ended the pause. Connections");
 }
 static void TestSignInNoNetwork(){
  var q=Known(new FakePlatform{Vpn="connecting",Exit=null,Entry=null,Net1="none"});var w=Make(q);Watch1(q,w,90,()=>{if(q.Seconds>15)q.Network="";});
  Same("",Status(w).S("network"),"network");Same("",Status(w).S("signIn"),"Cable out, no network at all. Asks to sign in to this Wi-Fi");
 }
 static void TestTimedPauseTrying(){
  Func<Auto> at=()=>{var b=new Auto();b.E.User.Set("Schedules","[{\"id\":\"a1\",\"time\":\"20:00\",\"days\":\"1111111\",\"kind\":\"pause\",\"minutes\":60}]");return b;};
  var a=at();a.A.Schedule(Trying,"",a.T);a.A.Schedule(OnX,"",a.T.AddSeconds(20));Same(1,a.Sent.Count,"Obscura was reconnecting for a moment at that time. Pauses");
 }
 static void TestTimedPausePaused(){
  var a=new Auto();a.E.User.Set("Schedules","[{\"id\":\"a1\",\"time\":\"20:00\",\"days\":\"1111111\",\"kind\":\"pause\",\"minutes\":60}]");
  a.E.User.Set(Engine.PauseName,Js.Make(("until",a.P.Unix+180000),("minutes",5),("job",Automation.Connect("","pause"))));long from=a.P.Unix;a.A.Schedule(Off1,"",a.T);
  Must(a.Sent.Count>0 || Automation.PausedUntil(a.E)>=from+3600000,"Paused by hand until 3 minutes past. The scheduled hour is dropped, and the VPN is back after "+(Automation.PausedUntil(a.E)-from)/60000+" minutes");
 }
 // Connected without a profile, then paused. The exit is gone, or silent, when the pause ends.
 static void TestPauseExitGone(){
  var p=Known(new FakePlatform());var e=Make(p);Ask(e,"{\"action\":\"disconnect\",\"minutes\":5}");p.Settle();Same("connectExit",Paused(e).O("job").S("action"),"job");
  var page=JsonNode.Parse(p.Pages[Engine.Api+"/exits2"]);var all=page["exits"].AsArray();all.Remove(all.First(x=>x.S("id")=="old-exit"));p.Pages[Engine.Api+"/exits2"]=Js.Text(page);p.Seconds+=301;
  Ask(e,Js.Text(Automation.Back(e,Paused(e).O("job"))));p.Settle();Same("connected",p.Vpn,"Exit left the list: "+Status(e).S("text")+" VPN");
 }
 static void TestPauseExitSilent(){
  var p=Known(new FakePlatform());var e=Make(p);Ask(e,"{\"action\":\"disconnect\",\"minutes\":5}");p.Settle();p.Silent.Add("old-exit");p.Seconds+=301;
  Ask(e,Js.Text(Automation.Back(e,Paused(e).O("job"))));p.Settle();Same("connected",p.Vpn,"Exit silent: "+Status(e).S("text")+" VPN");
 }
 // The same pauses, where nothing should change.
 static void TestPauseStays(){
  // A connection made during a pause still ends it, half a minute after the pause began at the latest.
  var a=new Auto();Action<long> begin=from=>a.E.User.Set(Engine.PauseName,Js.Make(("until",a.P.Unix+600000),("minutes",10),("from",from),("job",Automation.Connect("","pause"))));
  begin(a.P.Unix);a.A.Resume(OnX,"");Must(Paused(a.E)!=null,"Thrown away at once");a.P.Seconds+=31;a.A.Resume(OnX,"");Must(Paused(a.E)==null,"Still paused while connected");
  // A longer pause stays as it is when a shorter one was planned.
  a=new Auto();a.E.User.Set("Schedules","[{\"id\":\"a1\",\"time\":\"20:00\",\"days\":\"1111111\",\"kind\":\"pause\",\"minutes\":5}]");begin=from=>a.E.User.Set(Engine.PauseName,Js.Make(("until",a.P.Unix+3600000),("minutes",60),("job",Automation.Connect("Work","pause"))));
  begin(0);long until=Paused(a.E).L("until");a.A.Schedule(Off1,"",a.T);Same(until,Paused(a.E).L("until"),"A planned pause made it shorter");
  // Switched off for the day as before: no pause out of nothing.
  a=new Auto();a.E.User.Set("Schedules","[{\"id\":\"a1\",\"time\":\"20:00\",\"days\":\"1111111\",\"kind\":\"pause\",\"minutes\":5}]");a.A.Schedule(Off1,"",a.T);a.A.Schedule(OnX,"",a.T.AddSeconds(20));Must(a.Sent.Count==0 && Paused(a.E)==null,"Paused while the VPN was off");
  // Another network during a pause does end it.
  a=new Auto();a.E.User.Set("NetworkGuard","1");a.A.Guard("Cafe",OnX,"",a.T);begin(0);a.A.Guard("",Off1,"",a.T);a.A.Guard("Hotel",Off1,"",a.T.AddSeconds(10));Same(1,a.Sent.Count,"Another network during a pause");
  // Before its first try, a pause leaves alone what somebody else is connecting.
  a=new Auto();a.E.User.Set(Engine.PauseName,Js.Make(("until",a.P.Unix-1000),("minutes",1),("job",Automation.Connect("","pause"))));a.A.Resume(Trying,"");Same(0,a.Sent.Count,"Interrupted a connection");
 }
 // A linked network: a moment without it is not joining it again.
 static void TestPauseLinked(){
  foreach(bool pause in new[]{true,false}){
   var q=Known(new FakePlatform{Network="Office"});var w=Make(q);w.Profiles.Set("Work",LocalOnly);w.User.Set("Networks","[{\"network\":\"Office\",\"profile\":\"Work\"}]");w.User.Set("ActiveProfile","{\"exit\":\"old-exit\",\"profile\":\"Work\"}");int asked=0;bool off=false;
   Watch1(q,w,90,()=>{string f=Path.Combine(w.Data,"request.json");if(File.Exists(f)){asked++;File.Delete(f);}
    if(!off && q.Seconds>15){off=true;q.Vpn="disconnected";q.Exit=null;q.Entry=null;if(pause)w.User.Set(Engine.PauseName,Js.Make(("until",q.Unix+3600000),("minutes",60),("job",Automation.Connect("Work","pause"))));}
    q.Network=q.Seconds>30 && q.Seconds<45?"":"Office";});
   Same(pause?0:1,asked,"Connections after a moment without the network, paused "+pause);
  }
 }
 // Going back after a pause never leaves the country, and keeps to what the person never wants.
 static void TestPauseNearby(){
  foreach(bool gone in new[]{true,false}){
   var p=Known(new FakePlatform());var e=Make(p);Ask(e,"{\"action\":\"disconnect\",\"minutes\":5}");p.Settle();Never1(e,"old-spare");
   if(gone){var page=JsonNode.Parse(p.Pages[Engine.Api+"/exits2"]);var all=page["exits"].AsArray();all.Remove(all.First(x=>x.S("id")=="old-exit"));p.Pages[Engine.Api+"/exits2"]=Js.Text(page);}else p.Silent.Add("old-exit");
   p.Seconds+=301;Ask(e,Js.Text(Automation.Back(e,Paused(e).O("job"))));p.Settle();Must(p.Vpn!="connected" && !p.Wanted.Contains("new-exit") && !p.Wanted.Contains("old-spare"),"Went to "+string.Join(",",p.Wanted)+", gone "+gone);
  }
 }
}
}
