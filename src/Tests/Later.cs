using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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

 // One command in the terminal, with its options.
 static string Command(Engine e,params (string,string)[] options){
  var given=(Dictionary<string,string>)typeof(Program).GetField("given",Any).GetValue(null);given.Clear();foreach(var x in options)given[x.Item1]=x.Item2;
  var said=new StringWriter();e.Out=(t,c)=>said.WriteLine(t);var o=Console.Out;var i=Console.In;Console.SetOut(said);Console.SetIn(new StringReader("Q\n"));
  try{typeof(Program).GetMethod("Work",Any).Invoke(null,new object[]{e});}catch(TargetInvocationException x){said.WriteLine("ERROR "+x.InnerException.Message);}finally{Console.SetOut(o);Console.SetIn(i);given.Clear();}
  return said.ToString();
 }
 const string LocalOnly="{\"where\":\"Local\",\"countries\":\"\",\"exclude\":\"\",\"relay\":{\"only\":\"\",\"exclude\":\"\"},\"privacy\":true,\"test\":false}";
 // docs/terminal.md: "-NewExit: Move to another exit". By itself it opened the menu.
 static void TestNewExitAlone(){
  var p=Known(new FakePlatform());string said=Command(Make(p),("NewExit","1"),("PrivacyMode","1"),("CountryCode","NL"));
  Must(p.Wanted.Count>0 && p.Exit.S("id")!="old-exit","-NewExit did not move: "+said);
  // The profile this connection was made with says where the next one may be.
  p=Known(new FakePlatform());var e=Make(p);e.Profiles.Set("Home",LocalOnly);e.User.Set("ActiveProfile","{\"exit\":\"old-exit\",\"profile\":\"Home\"}");said=Command(e,("NewExit","1"),("CountryCode","DE"));
  Same("old-spare",p.Wanted.LastOrDefault(),"-NewExit with a profile for exits in Germany. "+said);
  // Countries given with it count instead.
  p=Known(new FakePlatform());e=Make(p);e.Profiles.Set("Home",LocalOnly);e.User.Set("ActiveProfile","{\"exit\":\"old-exit\",\"profile\":\"Home\"}");said=Command(e,("NewExit","1"),("PrivacyMode","1"),("ExitCountries","FR"),("CountryCode","DE"));
  Must(p.Exit.S("country_code")=="fr","-NewExit -ExitCountries FR went to "+p.Exit.S("id")+". "+said);
  p=Known(new FakePlatform{Vpn="disconnected",Exit=null,Entry=null});said=Command(Make(p),("NewExit","1"),("PrivacyMode","1"),("CountryCode","NL"));Must(p.Wanted.Count==0 && said.Contains("Connect first"),"-NewExit without a connection: "+said);
 }
 // Capitals do not matter in the options, so they may not matter further on either.
 static void TestSmallLetters(){
  foreach(string both in new[]{"Abroad","abroad"}){var p=Known(new FakePlatform());string said=Command(Make(p),("BothHops",both),("PrivacyMode","1"),("CountryCode","DE"));Must(p.Wanted.Count>0,"-BothHops "+both+": "+said);}
  foreach(string where in new[]{"Local","local"}){var p=Known(new FakePlatform());string said=Command(Make(p),("ExitId","old-spare"),("Where",where),("CountryCode","DE"));Must(p.Wanted.Contains("old-spare"),"-ExitId with -Where "+where+": "+said);}
 }
 static void TestOptions(){
  var known=(Dictionary<string,bool>)typeof(Program).GetField("Known",Any).GetValue(null);Must(!known.ContainsKey("Connect"),"-Help lists -Connect, which only opens the menu");
  string said=Command(Make(new FakePlatform()),("DnsAction","set"),("DnsSpec","quad9"));Must(said.Contains("-DnsSpec"),"-DnsSpec quad9 only says: "+said);
 }
 // [6] in the menu. "Cancelled" while Obscura goes on connecting is not cancelled.
 static void TestCancelLast(){
  int n=1,stopped=0;
  for(int at=0;at<=n;at++){
   var p=Known(new FakePlatform{Vpn="disconnected",Exit=null,Entry=null,Mode=at==0?"none":"cancel",At=at});var e=Make(p);e.CancelFile=p.Cancel=Path.Combine(e.Data,"cancel");p.Steps=0;bool cancelled=false;
   try{e.ConnectLast();}catch(OperationCanceledException){cancelled=true;}p.Settle();if(at==0){n=p.Steps;Same("connected",p.Vpn,"Connecting as last time");continue;}
   if(!cancelled)continue;stopped++;Must(p.Vpn=="disconnected","Cancelled at step "+at+" of "+n+", but Obscura is "+p.Vpn);
  }
  Must(stopped>0,"No step could be cancelled, so this shows nothing");
 }
}
}
