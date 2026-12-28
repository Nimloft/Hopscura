using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Hopscura {
// Faults found in 1.7.0 before its release, each with the test that showed it.
static partial class Tests {
 // Obscura had chosen the exit itself. Cancel goes back, and Obscura chooses another one. That is not "your previous connection was kept".
 static void TestCancelAuto(){
  foreach(var method in new[]{"connect","test"}){
   int n=1,other=0;
   for(int at=0;at<=n;at++){
    var p=Known(new FakePlatform{Auto="old-exit",Mode=at==0?"none":"cancel",At=at,Fast="new-exit"});var e=Make(p);p.Cancel=Path.Combine(e.Data,"cancel");
    p.Steps=0;var ask=method=="connect"?Js.Make(("action","connectExit"),("exit","new-exit")):Js.Make(("action","connect"),("where","International"),("method","test"),("privacyMode",true));
    File.WriteAllText(Path.Combine(e.Data,"request.json"),Js.Text(ask));Job.Run(e);p.Settle();if(at==0){n=p.Steps;continue;}
    var said=Status(e);if(said.S("stage")!="cancelled" || p.Vpn!="connected" || p.Exit.S("id")=="old-exit")continue;
    other++;Must(said.Is("moved"),method+", cancelled at step "+at+" of "+n+": you are at "+p.Exit.S("id")+" instead of old-exit, and it only says: "+Js.Text(said));
    var line=Js.Object(File.ReadLines(Path.Combine(e.Data,"events.ndjson")).Last());Must(!line.Is("kept"),method+": the timeline says the previous connection was kept: "+Js.Text(line));
   }
   Must(other>0,method+": no cancel ended at another exit, so this shows nothing");
  }
 }
 // The same when it fails instead.
 static void TestFailedAuto(){
  foreach(var method in new[]{"connect","test"}){
   int n=1,other=0;
   for(int at=0;at<=n;at++){
    var p=Known(new FakePlatform{Auto="old-exit",Mode=at==0?"none":"once",At=at,Fast="new-exit"});var e=Make(p);
    var ask=method=="connect"?Js.Make(("action","connectExit"),("exit","new-exit")):Js.Make(("action","connect"),("where","International"),("method","test"),("privacyMode",true));
    File.WriteAllText(Path.Combine(e.Data,"request.json"),Js.Text(ask));Job.Run(e);p.Settle();if(at==0){n=p.Steps;continue;}
    var said=Status(e);if(said.S("stage")!="error" || p.Vpn!="connected" || p.Exit.S("id")=="old-exit")continue;
    other++;Must(said.S("text").Contains("an exit that Obscura chose"),method+", failed at step "+at+" of "+n+" ("+p.Kind+"): you are at "+p.Exit.S("id")+" instead of old-exit, and it only says: "+said.S("text"));
   }
   Must(other>0,method+": no failure ended at another exit, so this shows nothing");
  }
 }
 // README: "An exit you chose yourself is never swapped for another". docs/terminal.md: "-Action: a rank number to connect to it".
 static void TestChosenRank(){
  Func<string,(FakePlatform,string)> go=pick=>{
   Func<List<string>,FakePlatform> run=silent=>{var p=Known(new FakePlatform{Silent=silent,Vpn="disconnected",Exit=null,Entry=null});try{Make(p).RankAndAct(new Route{HomeCode="NL",HomeSet=true,Privacy=true},false,pick);}catch(Exception){}return p;};
   string rank=run(new List<string>()).Wanted[0];return (run(new List<string>{rank}),rank);};
  foreach(var n in new[]{"2","3"}){var a=go(n);Must(a.Item1.Wanted.All(x=>x==a.Item2),"-Action "+n+" is "+a.Item2+". It did not answer, so it went to another exit: "+string.Join(", ",a.Item1.Wanted));}
  var first=go("1");Must(first.Item1.Vpn=="connected" && first.Item1.Exit.S("id")!=first.Item2,"The fastest one did not answer, and the next did not get its turn");
 }
 // -DnsAction blocking without its options.
 static void TestNoFilters(){
  foreach(var spec in new JsonNode[]{null,new JsonObject(),Js.Make(("ads",true))}){var p=new FakePlatform();var e=Make(p);string why="";try{e.DnsAction("blocking",spec);}catch(Exception x){why=x.Message;}Must(why!="" && !p.Sent.Contains("setDnsContentBlock"),"Turned every filter off without being asked, with "+(spec==null?"nothing":Js.Text(spec)));}
  var q=new FakePlatform();Make(q).DnsAction("blocking",Js.Make(("ad",false)));Must(q.Sent.Contains("setDnsContentBlock"),"One filter can still be turned off");
 }
}
}
